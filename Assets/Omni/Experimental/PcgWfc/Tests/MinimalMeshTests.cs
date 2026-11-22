using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.PcgWfc.Dots;
using PcgWfc.Pcg;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Tests{
    /// <summary>頂点の数がいちばん少ないメッシュ(<see cref="MinimalMeshJob"/>)と、遠いチャンクの大きなブロック(<see cref="VoxelLod"/>)。</summary>
    public sealed class MinimalMeshTests{
        private const float Block=0.5f;

        private sealed class Mesh{
            public float3[] Vertices;
            public float3[] Normals;
            public int[] Indices;
            public int VertexCount=>Vertices.Length;
            public int TriangleCount=>Indices.Length/3;
        }

        private static NativeArray<ulong> Input(IEnumerable<int3> body,IEnumerable<int3> neighborMinusX=null){
            var bits=new NativeArray<ulong>(7*VoxelChunk.Words,Allocator.TempJob,NativeArrayOptions.ClearMemory);
            foreach(int3 c in body){Set(bits,0,c);}
            if(neighborMinusX!=null){foreach(int3 c in neighborMinusX){Set(bits,1,c);}}
            return bits;
        }

        private static void Set(NativeArray<ulong> bits,int slot,int3 c){
            int i=VoxelChunk.Index(c.x,c.y,c.z);
            bits[slot*VoxelChunk.Words+(i>>6)]|=1UL<<(i&63);
        }

        private static Mesh RunMinimal(NativeArray<ulong> bits){
            var vertices=new NativeList<float3>(Allocator.TempJob);var normals=new NativeList<float3>(Allocator.TempJob);var indices=new NativeList<int>(Allocator.TempJob);
            try{
                new MinimalMeshJob{Bits=bits,BlockSize=Block,Vertices=vertices,Normals=normals,Indices=indices}.Run();
                return new Mesh{Vertices=vertices.AsArray().ToArray(),Normals=normals.AsArray().ToArray(),Indices=indices.AsArray().ToArray()};
            }finally{vertices.Dispose();normals.Dispose();indices.Dispose();}
        }

        private static Mesh RunGreedy(NativeArray<ulong> bits){
            var vertices=new NativeList<float3>(Allocator.TempJob);var normals=new NativeList<float3>(Allocator.TempJob);var indices=new NativeList<int>(Allocator.TempJob);
            try{
                new GreedyMeshJob{Bits=bits,BlockSize=Block,Vertices=vertices,Normals=normals,Indices=indices}.Run();
                return new Mesh{Vertices=vertices.AsArray().ToArray(),Normals=normals.AsArray().ToArray(),Indices=indices.AsArray().ToArray()};
            }finally{vertices.Dispose();normals.Dispose();indices.Dispose();}
        }

        /// <summary>法線ごとの、三角形の面積の合計。向き(法線と、三角形の回り方から決まる向きの内積の符号)も確かめる。</summary>
        private static Dictionary<int,double> AreaByNormal(Mesh mesh,out int wrongWinding,out int degenerate){
            var area=new Dictionary<int,double>();
            wrongWinding=0;degenerate=0;
            for(int t=0;t+2<mesh.Indices.Length;t+=3){
                float3 a=mesh.Vertices[mesh.Indices[t]],b=mesh.Vertices[mesh.Indices[t+1]],c=mesh.Vertices[mesh.Indices[t+2]];
                float3 n=mesh.Normals[mesh.Indices[t]];
                float3 cross=math.cross(b-a,c-a);
                double a2=math.length(cross)*0.5;
                if(a2<1e-9){degenerate++;continue;}
                if(math.dot(cross,n)<0f){wrongWinding++;}
                int key=(int)math.round(n.x)*1+(int)math.round(n.y)*3+(int)math.round(n.z)*9+100;
                area[key]=(area.TryGetValue(key,out double v)?v:0)+a2;
            }
            return area;
        }

        private static int VerticesWithNormal(Mesh mesh,float3 normal){
            int n=0;
            for(int i=0;i<mesh.Vertices.Length;i++){if(math.all(mesh.Normals[i]==normal)){n++;}}
            return n;
        }

        private static int TrianglesWithNormal(Mesh mesh,float3 normal){
            int n=0;
            for(int t=0;t+2<mesh.Indices.Length;t+=3){if(math.all(mesh.Normals[mesh.Indices[t]]==normal)){n++;}}
            return n;
        }

        [Test]
        public void ASingleBlockHasTwentyFourVerticesAndTwelveTriangles(){
            using var bits=Input(new[]{new int3(5,6,7)});
            Mesh mesh=RunMinimal(bits.GetSubArray(0,bits.Length));
            Assert.That(mesh.VertexCount,Is.EqualTo(24),"面ごとに 4 つ(法線が違う頂点は別)");
            Assert.That(mesh.TriangleCount,Is.EqualTo(12));
        }

        [Test]
        public void AFullChunkHasOnlyItsSixFacesAsFourVerticesEach(){
            var all=new List<int3>();
            for(int z=0;z<32;z++){for(int y=0;y<32;y++){for(int x=0;x<32;x++){all.Add(new int3(x,y,z));}}}
            using var bits=Input(all);
            Mesh mesh=RunMinimal(bits);
            Assert.That(mesh.VertexCount,Is.EqualTo(24),"面の中の格子の点は、1 つも作らない");
            Assert.That(mesh.TriangleCount,Is.EqualTo(12));
        }

        [Test]
        public void ALShapedTopFaceUsesOnlyItsSixCorners(){
            // 1 ブロック厚の L 字(y=0 の層)。上の面は、角が 6 つの多角形。
            using var bits=Input(new[]{new int3(0,0,0),new int3(1,0,0),new int3(0,0,1)});
            Mesh mesh=RunMinimal(bits);
            Assert.That(VerticesWithNormal(mesh,new float3(0,1,0)),Is.EqualTo(6),"上の面の頂点は、L 字の角の 6 つだけ(直線の途中の点を作らない)");
            Assert.That(TrianglesWithNormal(mesh,new float3(0,1,0)),Is.EqualTo(4));
        }

        [Test]
        public void ARingTopFaceUsesTheOuterAndInnerCornersOnly(){
            var ring=new List<int3>();
            for(int z=0;z<3;z++){for(int x=0;x<3;x++){if(!(x==1&&z==1)){ring.Add(new int3(x,0,z));}}}
            using var bits=Input(ring);
            Mesh mesh=RunMinimal(bits);
            Assert.That(VerticesWithNormal(mesh,new float3(0,1,0)),Is.EqualTo(8),"外周の 4 つと、穴の 4 つ");
            Assert.That(TrianglesWithNormal(mesh,new float3(0,1,0)),Is.EqualTo(8),"穴のある四角は、三角形 8 つ");
        }

        [Test]
        public void TheAreaPerDirectionAndTheWindingMatchTheGreedyMeshOnRandomShapes(){
            for(int seed=1;seed<=6;seed++){
                var rng=new Unity.Mathematics.Random((uint)(seed*7919));
                var cells=new List<int3>();
                float density=0.15f+0.12f*seed;
                for(int z=0;z<32;z++){for(int y=0;y<32;y++){for(int x=0;x<32;x++){
                    // 塊と散らばりを混ぜる(穴・斜めに接する形も出る)。
                    bool blob=math.length(new float3(x,y,z)-16f)<6f+seed;
                    if(blob||rng.NextFloat()<density*0.5f){cells.Add(new int3(x,y,z));}
                }}}
                using var bits=Input(cells);
                Mesh minimal=RunMinimal(bits);
                Mesh greedy=RunGreedy(bits);
                Dictionary<int,double> minimalArea=AreaByNormal(minimal,out int minimalWrong,out int minimalDegenerate);
                Dictionary<int,double> greedyArea=AreaByNormal(greedy,out int greedyWrong,out _);
                Assert.That(minimalDegenerate,Is.EqualTo(0),"面積 0 の三角形は作らない(seed "+seed+")");
                // 回り方は、全部同じ向き(Unity の規約によって、全部が 0 または全部)で、貪欲法と同じ側になる。
                Assert.That(minimalWrong==0||minimalWrong==minimal.TriangleCount,Is.True,"回り方がそろっている(seed "+seed+")");
                Assert.That(greedyWrong==0||greedyWrong==greedy.TriangleCount,Is.True);
                Assert.That(minimalWrong==0,Is.EqualTo(greedyWrong==0),"貪欲法と同じ側の回り方(seed "+seed+")");
                Assert.That(minimalArea.Count,Is.EqualTo(greedyArea.Count));
                foreach(KeyValuePair<int,double> pair in greedyArea){
                    Assert.That(minimalArea[pair.Key],Is.EqualTo(pair.Value).Within(1e-3),"向き "+pair.Key+" の面積の合計(seed "+seed+")");
                }
                Assert.That(minimal.VertexCount,Is.LessThan(greedy.VertexCount),"頂点は、貪欲法より少ない(seed "+seed+")");
                TestContext.Out.WriteLine("seed "+seed+": 貪欲法 "+greedy.VertexCount+" 頂点 / "+greedy.TriangleCount+" 三角形 → 最小 "+minimal.VertexCount+" 頂点 / "+minimal.TriangleCount+" 三角形");
            }
        }

        [Test]
        public void ACheckerboardFinishesAndKeepsEveryFace(){
            var cells=new List<int3>();
            for(int z=0;z<32;z++){for(int y=0;y<32;y++){for(int x=0;x<32;x++){if(((x+y+z)&1)==0){cells.Add(new int3(x,y,z));}}}}
            using var bits=Input(cells);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            Mesh minimal=RunMinimal(bits);
            watch.Stop();
            Mesh greedy=RunGreedy(bits);
            Dictionary<int,double> minimalArea=AreaByNormal(minimal,out _,out int degenerate);
            Dictionary<int,double> greedyArea=AreaByNormal(greedy,out _,out _);
            Assert.That(degenerate,Is.EqualTo(0));
            foreach(KeyValuePair<int,double> pair in greedyArea){Assert.That(minimalArea[pair.Key],Is.EqualTo(pair.Value).Within(1e-2));}
            Assert.That(watch.Elapsed.TotalSeconds,Is.LessThan(5.0),"最悪の形でも、止まらず、現実的な時間で終わる");
            TestContext.Out.WriteLine("市松: 最小 "+minimal.VertexCount+" 頂点、"+watch.Elapsed.TotalMilliseconds.ToString("0")+" ms");
        }

        [Test]
        public void ACoarserLevelMakesLargerBlocksAndFewerVertices(){
            var rng=new Unity.Mathematics.Random(12345);
            var cells=new List<int3>();
            for(int z=0;z<32;z++){for(int y=0;y<32;y++){for(int x=0;x<32;x++){
                if(math.length(new float3(x,y,z)-16f)<11f&&rng.NextFloat()<0.9f){cells.Add(new int3(x,y,z));}
            }}}
            var counts=new int[VoxelLod.MaxLevel+1];
            for(int level=0;level<=VoxelLod.MaxLevel;level++){
                using var bits=Input(cells);
                VoxelLod.Coarsen(bits,7,level);
                counts[level]=RunMinimal(bits).VertexCount;
            }
            TestContext.Out.WriteLine("レベルごとの頂点: "+string.Join(", ",counts));
            for(int level=1;level<=VoxelLod.MaxLevel;level++){Assert.That(counts[level],Is.LessThanOrEqualTo(counts[level-1]),"レベル "+level+" は、1 つ細かいレベル以下の頂点");}
            Assert.That(counts[VoxelLod.MaxLevel],Is.EqualTo(24),"最大のレベルは、チャンク全体が 1 つの大きなブロック(24 頂点)");
            Assert.That(counts[2],Is.LessThan(counts[0]/2),"大きなブロックにすると、頂点が大きく減る");
        }

        [Test]
        public void CoarsenFillsEveryGroupThatHasAnySolidBlockAndNothingElse(){
            using var bits=Input(new[]{new int3(3,5,7)});
            VoxelLod.Coarsen(bits,7,2);   // 4×4×4 のまとまり
            int count=0;
            for(int i=0;i<VoxelChunk.Words;i++){count+=math.countbits(bits[i]);}
            Assert.That(count,Is.EqualTo(64),"4×4×4 のまとまりが、全部埋まる");
            int idx=VoxelChunk.Index(0,4,4);
            Assert.That(((bits[idx>>6]>>(idx&63))&1UL)!=0,Is.True,"(3,5,7) を含むまとまりの角");
            idx=VoxelChunk.Index(4,4,4);
            Assert.That(((bits[idx>>6]>>(idx&63))&1UL)!=0,Is.False,"隣のまとまりは空のまま");
            using var untouched=Input(new[]{new int3(3,5,7)});
            VoxelLod.Coarsen(untouched,7,0);
            int c0=0;for(int i=0;i<VoxelChunk.Words;i++){c0+=math.countbits(untouched[i]);}
            Assert.That(c0,Is.EqualTo(1),"レベル 0 は何もしない");
        }

        [Test]
        public void TheLevelGrowsByOneEveryTimeTheDistanceDoubles(){
            Assert.That(VoxelLod.LevelForDistance(10,48,5),Is.EqualTo(0));
            Assert.That(VoxelLod.LevelForDistance(48,48,5),Is.EqualTo(0),"ちょうど基準の距離は、まだ細かい");
            Assert.That(VoxelLod.LevelForDistance(49,48,5),Is.EqualTo(1));
            Assert.That(VoxelLod.LevelForDistance(96,48,5),Is.EqualTo(1));
            Assert.That(VoxelLod.LevelForDistance(97,48,5),Is.EqualTo(2));
            Assert.That(VoxelLod.LevelForDistance(1e9,48,5),Is.EqualTo(5),"最大のレベルで止まる");
            Assert.That(VoxelLod.LevelForDistance(1e9,48,3),Is.EqualTo(3),"上限を指定できる");
        }

        [Test]
        public void ChangingTheWantedLevelMarksOnlyNonEmptyChangedChunksDirty(){
            var world=new VoxelWorld(new int3(2,1,1),Allocator.TempJob);
            try{
                world.Set(new int3(3,3,3),true);   // チャンク 0 にだけ中身
                for(int i=0;i<world.ChunkCount;i++){world.ClearDirty(i);}
                world.SetWantedLevel(0,0);
                Assert.That(world.DirtyCount,Is.EqualTo(0),"同じレベルなら何もしない");
                world.SetWantedLevel(1,3);
                Assert.That(world.DirtyCount,Is.EqualTo(0),"空のチャンクは、作り直さない");
                world.SetWantedLevel(0,3);
                Assert.That(world.IsDirty(0),Is.True);
                world.SetBuiltLevel(0,3);world.ClearDirty(0);
                world.SetWantedLevel(0,3);
                Assert.That(world.DirtyCount,Is.EqualTo(0),"作り終えたレベルと同じなら、作り直さない");
            }finally{world.Dispose();}
        }

        [Test]
        public void TheMeshSystemBuildsALowerVertexMeshForAFarChunk(){
            var voxels=new VoxelWorld(new int3(1,1,1),Allocator.Persistent);
            var rng=new Unity.Mathematics.Random(99);
            for(int z=0;z<32;z++){for(int y=0;y<32;y++){for(int x=0;x<32;x++){
                if(math.length(new float3(x,y,z)-16f)<12f&&rng.NextFloat()<0.9f){voxels.Set(new int3(x,y,z),true);}
            }}}
            using var world=new World("MinimalMeshSystemTestWorld",WorldFlags.Game);
            try{
                using var sim=new DebrisSimulation(world);
                sim.AttachVoxelWorld(voxels,double3.zero,100,8);
                sim.Update();
                int near=sim.MeshOutput.Items[0].VertexCount;
                Assert.That(voxels.BuiltLevel(0),Is.EqualTo(0));
                // 作った分を取り込んだことにして、列を空にする(arena の代わり)。
                RefRW<VoxelMeshOutput> output=world.EntityManager.GetComponentDataRW<VoxelMeshOutput>(world.EntityManager.CreateEntityQuery(typeof(VoxelMeshOutput)).GetSingletonEntity());
                output.ValueRW.Items.Clear();output.ValueRW.Vertices.Clear();output.ValueRW.Normals.Clear();output.ValueRW.Indices.Clear();
                voxels.SetWantedLevel(0,3);
                sim.Update();
                int far=sim.MeshOutput.Items[0].VertexCount;
                Assert.That(voxels.BuiltLevel(0),Is.EqualTo(3));
                Assert.That(far,Is.LessThan(near/4),"遠いレベルは、頂点がずっと少ない(近い "+near+" → 遠い "+far+")");
                TestContext.Out.WriteLine("システム: レベル 0 "+near+" 頂点 → レベル 3 "+far+" 頂点");
            }finally{voxels.Dispose();}
        }
        /// <summary>1 つのチャンクのビット列(1 スロット)を、レベル level で粗くしたあとの、ブロックの有無(x + 32·(y + 32·z))。</summary>
        private static bool[] Displayed(List<int3> cells,int level){
            using var bits=Input(cells);
            VoxelLod.CoarsenSlot(bits,0,level);
            var result=new bool[VoxelChunk.Cells];
            for(int i=0;i<result.Length;i++){result[i]=((bits[i>>6]>>(i&63))&1UL)!=0;}
            return result;
        }

        /// <summary>面(法線 normal)のうち、平面(軸 axis の値が plane)の上にある三角形の面積の合計。</summary>
        private static double AreaOnPlane(Mesh mesh,float3 normal,int axis,float plane){
            double area=0;
            for(int t=0;t+2<mesh.Indices.Length;t+=3){
                float3 a=mesh.Vertices[mesh.Indices[t]],b=mesh.Vertices[mesh.Indices[t+1]],c=mesh.Vertices[mesh.Indices[t+2]];
                if(!math.all(mesh.Normals[mesh.Indices[t]]==normal)){continue;}
                if(math.abs(a[axis]-plane)>1e-4f||math.abs(b[axis]-plane)>1e-4f||math.abs(c[axis]-plane)>1e-4f){continue;}
                area+=math.length(math.cross(b-a,c-a))*0.5;
            }
            return area;
        }

        [Test]
        public void ChunkBordersAtDifferentLevelsDrawEveryFaceExactlyOnce(){
            // A(本体)の +X に B が隣り合う。境目の細かい 1 マスごとに、A が描く面(A が埋まり、B が空)と、B が描く面(B が埋まり、A が空)が、
            // 隙間も重なりもなく決まる(各チャンクは、隣を、隣が描いているレベルで粗くして、面を隠すかを決める)。
            int[][] pairs={new[]{0,3},new[]{3,0},new[]{2,5},new[]{5,0},new[]{1,1},new[]{4,2}};
            int totalBorderCells=0,mismatchedWithOldScheme=0;
            for(int p=0;p<pairs.Length;p++){
                int levelA=pairs[p][0],levelB=pairs[p][1];
                var rng=new Unity.Mathematics.Random((uint)(1000+p*31));
                var cellsA=new List<int3>();var cellsB=new List<int3>();
                for(int z=0;z<32;z++){for(int y=0;y<32;y++){for(int x=0;x<32;x++){
                    if(rng.NextFloat()<0.35f&&(x>=20||y<10)){cellsA.Add(new int3(x,y,z));}
                    if(rng.NextFloat()<0.35f&&(x<12||z<10)){cellsB.Add(new int3(x,y,z));}
                }}}
                bool[] shownA=Displayed(cellsA,levelA),shownB=Displayed(cellsB,levelB);
                // A のメッシュ: 本体 A(levelA)、+X の隣 B(levelB)。
                using var inputA=Input(cellsA);
                foreach(int3 c in cellsB){Set(inputA,2,c);}
                VoxelLod.CoarsenSlot(inputA,0,levelA);VoxelLod.CoarsenSlot(inputA,2,levelB);
                Mesh meshA=RunMinimal(inputA);
                // B のメッシュ: 本体 B(levelB)、-X の隣 A(levelA)。
                using var inputB=Input(cellsB,cellsA);
                VoxelLod.CoarsenSlot(inputB,0,levelB);VoxelLod.CoarsenSlot(inputB,1,levelA);
                Mesh meshB=RunMinimal(inputB);
                int onlyA=0,onlyB=0;
                for(int z=0;z<32;z++){for(int y=0;y<32;y++){
                    bool a=shownA[VoxelChunk.Index(31,y,z)],b=shownB[VoxelChunk.Index(0,y,z)];
                    if(a&&!b){onlyA++;}
                    if(b&&!a){onlyB++;}
                }}
                double cell=Block*Block;
                Assert.That(AreaOnPlane(meshA,new float3(1,0,0),0,32*Block),Is.EqualTo(onlyA*cell).Within(1e-3),"A が境目に描く面積(レベル "+levelA+" / "+levelB+")");
                Assert.That(AreaOnPlane(meshB,new float3(-1,0,0),0,0f),Is.EqualTo(onlyB*cell).Within(1e-3),"B が境目に描く面積(レベル "+levelB+" / "+levelA+")");
                totalBorderCells+=onlyA+onlyB;
                // 負の対照: 旧方式(隣を、自分のレベルで粗くする)では、レベルが違うと、この面積が合わない(隙間か重なりができる)。
                if(levelA!=levelB){
                    using var oldInputA=Input(cellsA);
                    foreach(int3 c in cellsB){Set(oldInputA,2,c);}
                    VoxelLod.CoarsenSlot(oldInputA,0,levelA);VoxelLod.CoarsenSlot(oldInputA,2,levelA);
                    double oldArea=AreaOnPlane(RunMinimal(oldInputA),new float3(1,0,0),0,32*Block);
                    if(Math.Abs(oldArea-onlyA*cell)>1e-3){mismatchedWithOldScheme++;}
                }
            }
            Assert.That(mismatchedWithOldScheme,Is.GreaterThan(0),"旧方式では、境目の面が合わない組がある(この試験が、隙間・重なりを検出できる)");
            Assert.That(totalBorderCells,Is.GreaterThan(500),"試験の形に、境目の面が十分にある(面積が 0 どうしの一致を合格にしない)");
        }
    }
}
