using System;
using System.Collections.Generic;
using NUnit.Framework;
using PcgWfc.Pcg;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Tests{
    /// <summary>チャンクの立方体のデータ(<see cref="VoxelWorld"/>)。管理されたオブジェクトを持たず、Job からそのまま読み書きできる。</summary>
    public sealed class VoxelWorldTests{
        [Test]
        public void SetAndGetAreSymmetricAndCountsFollow(){
            var world=new VoxelWorld(new int3(2,2,2),Allocator.TempJob);
            try{
                Assert.That(world.CellCounts,Is.EqualTo(new int3(64)));
                Assert.That(world.Set(new int3(33,5,60),true),Is.True);
                Assert.That(world.Set(new int3(33,5,60),true),Is.False,"同じ値なら変わらない");
                Assert.That(world.Get(new int3(33,5,60)),Is.True);
                Assert.That(world.TotalBlocks,Is.EqualTo(1));
                Assert.That(world.Counts[world.ChunkIndex(new int3(1,0,1))],Is.EqualTo(1));
                Assert.That(world.Set(new int3(33,5,60),false),Is.True);
                Assert.That(world.TotalBlocks,Is.EqualTo(0));
                Assert.That(world.Set(new int3(-1,0,0),true),Is.False,"立方体の外は変わらない");
                Assert.That(world.Get(new int3(64,0,0)),Is.False);
            }finally{world.Dispose();}
        }

        [Test]
        public void ChunkIndexAndCoordAreInverse(){
            var world=new VoxelWorld(new int3(3,4,5),Allocator.TempJob);
            try{
                for(int i=0;i<world.ChunkCount;i++){Assert.That(world.ChunkIndex(world.ChunkCoord(i)),Is.EqualTo(i));}
            }finally{world.Dispose();}
        }

        [Test]
        public void ABlockOnAChunkBorderMarksTheFilledNeighborDirty(){
            var world=new VoxelWorld(new int3(2,1,1),Allocator.TempJob);
            try{
                world.Set(new int3(40,0,0),true);                   // チャンク 1 に 1 つ置く。
                for(int i=0;i<world.ChunkCount;i++){world.ClearDirty(i);}
                Assert.That(world.DirtyCount,Is.EqualTo(0));
                world.Set(new int3(31,0,0),true);                   // チャンク 0 の +X の端。隣(チャンク 1)にも、面が変わる。
                Assert.That(world.IsDirty(0),Is.True);
                Assert.That(world.IsDirty(1),Is.True,"境目の隣の印も立つ");
                Assert.That(world.DirtyCount,Is.EqualTo(2));
                world.ClearDirty(0);world.ClearDirty(1);
                world.Set(new int3(10,0,0),true);                   // 境目ではない。
                Assert.That(world.IsDirty(0),Is.True);
                Assert.That(world.IsDirty(1),Is.False);
            }finally{world.Dispose();}
        }

        [Test]
        public void ARemoveSphereJobRemovesExactlyTheBlocksInsideTheSphere(){
            var world=new VoxelWorld(new int3(2,2,2),Allocator.TempJob);
            var removed=new NativeList<int3>(64,Allocator.TempJob);
            try{
                var all=new List<int3>();
                for(int z=0;z<64;z++){for(int y=0;y<64;y++){for(int x=0;x<64;x++){
                    var c=new int3(x,y,z);
                    if(((x*7+y*13+z*5)%3)!=0){world.Set(c,true);all.Add(c);}
                }}}
                long before=world.TotalBlocks;
                var center=new double3(16.2,20.1,15.7);
                const double radius=5.3,blockSize=0.5;
                new VoxelRemoveSphereJob{World=world,Center=center,Radius=radius,BlockSize=blockSize,Max=int.MaxValue,Removed=removed}.Run();
                var expected=new HashSet<int3>();
                foreach(int3 c in all){
                    double3 d=((double3)c+0.5)*blockSize-center;
                    if(math.lengthsq(d)<=radius*radius){expected.Add(c);}
                }
                Assert.That(removed.Length,Is.EqualTo(expected.Count));
                for(int i=0;i<removed.Length;i++){
                    Assert.That(expected.Contains(removed[i]),Is.True);
                    Assert.That(world.Get(removed[i]),Is.False);
                }
                Assert.That(world.TotalBlocks,Is.EqualTo(before-expected.Count));
                // 上限を付けると、その数だけ消す。
                removed.Clear();
                new VoxelRemoveSphereJob{World=world,Center=new double3(8,8,8),Radius=20,BlockSize=blockSize,Max=7,Removed=removed}.Run();
                Assert.That(removed.Length,Is.EqualTo(7));
            }finally{removed.Dispose();world.Dispose();}
        }

        [Test]
        public void MeshInputHasTheBodyAndTheFilledNeighborsOnly(){
            var world=new VoxelWorld(new int3(3,1,1),Allocator.TempJob);
            var input=new NativeArray<ulong>(7*VoxelWorld.Words,Allocator.TempJob);
            try{
                world.Set(new int3(33,1,1),true);   // 真ん中のチャンク(本体)
                world.Set(new int3(2,0,0),true);    // -X の隣
                world.Set(new int3(70,0,0),true);   // +X の隣
                world.AssembleMeshInput(new int3(1,0,0),input);
                int Count(int slot){int sum=0;for(int i=0;i<VoxelWorld.Words;i++){sum+=math.countbits(input[slot*VoxelWorld.Words+i]);}return sum;}
                Assert.That(Count(0),Is.EqualTo(1));
                Assert.That(Count(1),Is.EqualTo(1),"-X");
                Assert.That(Count(2),Is.EqualTo(1),"+X");
                for(int slot=3;slot<7;slot++){Assert.That(Count(slot),Is.EqualTo(0),"立方体の外・空");}
            }finally{input.Dispose();world.Dispose();}
        }

        [Test]
        public void RecountMakesTheCountsMatchBitsFilledByAJob(){
            var world=new VoxelWorld(new int3(1,1,1),Allocator.TempJob);
            var points=new PointSet(1,Allocator.TempJob);
            try{
                points.Add(new double3(4),new float3(4),0,1);
                points.Scale[0]=new float3(8);
                new VoxelFillJob{Chunk=world.Chunk(0),Points=points,Origin=new double3(0),BlockSize=0.5}.Run();
                world.RecountChunk(0);
                Assert.That(world.Counts[0],Is.EqualTo(16*16*16));
                Assert.That(world.TotalBlocks,Is.EqualTo(16*16*16));
                Assert.That(world.IsDirty(0),Is.True,"中身のあるチャンクは、メッシュを作る必要がある");
            }finally{points.Dispose();world.Dispose();}
        }

        [Test]
        public void ThePublicSubdivideJobGivesTheSameBoxesAsTheNode(){
            // 管理されたクラス(PcgGenerator)を通さず、公開の Job を直接組んでも、同じ箱になる。
            var layout=new GridLayout3D(4096);
            var key=new GenerationKey(1,20261122);
            SubdivisionRules rules=SubdivisionRules.Megastructure();
            var node=new SubdivideNode(1,layout,rules,10,4);
            RegionId region=default;
            int expectedCount=0;
            for(int z=-2;z<2&&expectedCount==0;z++){for(int y=-2;y<2&&expectedCount==0;y++){for(int x=-2;x<2&&expectedCount==0;x++){
                region=layout.Region(2,x,y,z);
                using var probe=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline);
                probe.Begin(key,region,layout.Bounds(region));
                probe.Step();
                expectedCount=probe.Points.Length;
            }}}
            Assert.That(expectedCount,Is.GreaterThan(0));
            using var reference=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline);
            reference.Begin(key,region,layout.Bounds(region));
            reference.Step();
            var points=new PointSet(16,Allocator.TempJob);
            var failures=new NativeReference<int>(Allocator.TempJob);
            SubdivisionTable table=rules.Allocate(Allocator.TempJob);
            try{
                SubdivideRegionJob job=node.CreateJob(key,region,layout.Bounds(region),table,points,failures);
                job.Schedule().Complete();
                Assert.That(failures.Value,Is.EqualTo(0));
                Assert.That(points.Length,Is.EqualTo(reference.Points.Length));
                for(int i=0;i<points.Length;i++){
                    Assert.That(points.StableId[i],Is.EqualTo(reference.Points.StableId[i]));
                    Assert.That(points.World[i],Is.EqualTo(reference.Points.World[i]));
                    Assert.That(points.Scale[i],Is.EqualTo(reference.Points.Scale[i]));
                }
            }finally{table.Dispose();points.Dispose();failures.Dispose();}
        }
    }
}
