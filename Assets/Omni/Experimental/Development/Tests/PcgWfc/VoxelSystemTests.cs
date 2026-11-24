using NUnit.Framework;
using Omni.PcgWfc.Dots;
using PcgWfc.Pcg;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Tests{
    /// <summary>着地の書き戻しと、メッシュの作り直しを、DOTS の System(Burst)で動かしたときの結果。</summary>
    public sealed class VoxelSystemTests{
        private static VoxelWorld MakeFloor(){
            var world=new VoxelWorld(new int3(1,1,1),Allocator.Persistent);
            for(int z=0;z<32;z++){for(int x=0;x<32;x++){for(int y=0;y<4;y++){world.Set(new int3(x,y,z),true);}}}
            return world;
        }

        private static void AddLandingBlock(EntityManager em,float3 hit){
            Entity e=em.CreateEntity(typeof(DebrisBlock));
            em.SetComponentData(e,new DebrisBlock{P0=float3.zero,EndTime=1f,Lands=1,HitPosition=hit,HitNormal=new float3(0,1,0),SpinAxis=new float3(0,1,0)});
        }

        [Test]
        public void TheLandingSystemWritesALandingIntoTheStaticMassWhereTheSearchSays(){
            VoxelWorld voxels=MakeFloor();
            using var world=new World("VoxelSystemTestWorld",WorldFlags.Game);
            try{
                using var sim=new DebrisSimulation(world);
                sim.AttachVoxelWorld(voxels,double3.zero,100,8);
                var hit=new float3(8.1f,2.1f,8.1f);
                var landing=new DebrisLanding{HitPosition=hit,HitNormal=new float3(0,1,0)};
                Assert.That(VoxelLanding.TryFindFreeCell(voxels,double3.zero,in landing,out int3 expected,out _),Is.True);
                long before=voxels.TotalBlocks;
                AddLandingBlock(sim.EntityManager,hit);
                sim.Clock=1.5f;
                sim.Update();
                Assert.That(sim.WriteStats.Written,Is.EqualTo(1));
                Assert.That(voxels.TotalBlocks,Is.EqualTo(before+1));
                Assert.That(voxels.Get(expected),Is.True,"System は、同じ探し方で決めた場所へ書く");
                Assert.That(sim.PendingLandings,Is.EqualTo(0));
            }finally{voxels.Dispose();}
        }

        [Test]
        public void TheLandingSystemCountsLandingsItCannotWriteByReason(){
            VoxelWorld voxels=MakeFloor();
            using var world=new World("VoxelSystemTestWorldDrop",WorldFlags.Game);
            try{
                using var sim=new DebrisSimulation(world);
                sim.AttachVoxelWorld(voxels,double3.zero,100,8);
                AddLandingBlock(sim.EntityManager,new float3(-50,2,2));     // 立方体の外
                sim.Clock=1.5f;
                sim.Update();
                Assert.That(sim.WriteStats.Written,Is.EqualTo(0));
                Assert.That(sim.WriteStats.DroppedOutOfRange,Is.EqualTo(1));
                Assert.That(sim.WriteStats.DroppedNoSpace,Is.EqualTo(0));
            }finally{voxels.Dispose();}
        }

        [Test]
        public void TheLandingSystemWritesNoMoreThanItsBudgetPerFrameAndKeepsTheRest(){
            VoxelWorld voxels=MakeFloor();
            using var world=new World("VoxelSystemTestWorldBudget",WorldFlags.Game);
            try{
                using var sim=new DebrisSimulation(world);
                sim.AttachVoxelWorld(voxels,double3.zero,2,8);
                for(int i=0;i<5;i++){AddLandingBlock(sim.EntityManager,new float3(2+i*1.5f,2.1f,8.1f));}
                sim.Clock=1.5f;
                sim.Update();
                Assert.That(sim.WriteStats.Written,Is.EqualTo(2));
                Assert.That(sim.PendingLandings,Is.EqualTo(3),"残りは次のフレームへ回る");
                sim.Update();
                Assert.That(sim.WriteStats.Written,Is.EqualTo(4));
                sim.Update();
                Assert.That(sim.WriteStats.Written,Is.EqualTo(5));
                Assert.That(sim.PendingLandings,Is.EqualTo(0));
            }finally{voxels.Dispose();}
        }

        [Test]
        public void TheMeshSystemMakesTheSameMeshAsTheMinimalJobAndClearsTheDirtyMarks(){
            VoxelWorld voxels=MakeFloor();
            using var world=new World("VoxelSystemTestWorldMesh",WorldFlags.Game);
            try{
                using var sim=new DebrisSimulation(world);
                sim.AttachVoxelWorld(voxels,double3.zero,100,8);
                Assert.That(voxels.DirtyCount,Is.EqualTo(1));
                var input=new NativeArray<ulong>(7*VoxelWorld.Words,Allocator.TempJob);
                var vertices=new NativeList<float3>(Allocator.TempJob);
                var normals=new NativeList<float3>(Allocator.TempJob);
                var indices=new NativeList<int>(Allocator.TempJob);
                try{
                    voxels.AssembleMeshInput(int3.zero,input);
                    new MinimalMeshJob{Bits=input,BlockSize=0.5f,Vertices=vertices,Normals=normals,Indices=indices}.Run();
                    sim.Update();
                    VoxelMeshOutput output=sim.MeshOutput;
                    Assert.That(output.Items.Length,Is.EqualTo(1));
                    Assert.That(output.Items[0].VertexCount,Is.EqualTo(vertices.Length));
                    Assert.That(output.Items[0].IndexCount,Is.EqualTo(indices.Length));
                    for(int i=0;i<vertices.Length;i++){Assert.That(output.Vertices[i],Is.EqualTo(vertices[i]));}
                    for(int i=0;i<indices.Length;i++){Assert.That(output.Indices[i],Is.EqualTo(indices[i]));}
                    Assert.That(voxels.DirtyCount,Is.EqualTo(0),"作り直したチャンクの印は消える");
                }finally{input.Dispose();vertices.Dispose();normals.Dispose();indices.Dispose();}
            }finally{voxels.Dispose();}
        }

        [Test]
        public void TheMeshSystemRebuildsOnlyTheBudgetPerFrame(){
            var voxels=new VoxelWorld(new int3(3,1,1),Allocator.Persistent);
            using var world=new World("VoxelSystemTestWorldMeshBudget",WorldFlags.Game);
            try{
                for(int c=0;c<3;c++){voxels.Set(new int3(c*32+5,5,5),true);}
                using var sim=new DebrisSimulation(world);
                sim.AttachVoxelWorld(voxels,double3.zero,100,2);
                sim.Update();
                Assert.That(sim.MeshOutput.Items.Length,Is.EqualTo(2));
                Assert.That(voxels.DirtyCount,Is.EqualTo(1));
                sim.Update();
                Assert.That(sim.MeshOutput.Items.Length,Is.EqualTo(3));
                Assert.That(voxels.DirtyCount,Is.EqualTo(0));
            }finally{voxels.Dispose();}
        }
    }
}
