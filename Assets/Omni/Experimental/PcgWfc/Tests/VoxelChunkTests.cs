using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PcgWfc.Pcg;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Tests{
    public sealed class VoxelChunkTests{
        private const double BlockSize=0.5;

        private static void Fill(ref VoxelChunk chunk,PointSet points,double3 origin){
            new VoxelFillJob{Chunk=chunk,Points=points,Origin=origin,BlockSize=BlockSize}.Run();
        }

        private static PointSet Boxes(params (double3 min,double3 max)[] boxes){
            var points=new PointSet(boxes.Length,Allocator.TempJob);
            for(int i=0;i<boxes.Length;i++){
                double3 center=(boxes[i].min+boxes[i].max)*0.5;
                points.Add(center,(float3)center,0,(ulong)i);
                points.Scale[points.Length-1]=(float3)(boxes[i].max-boxes[i].min);
            }
            return points;
        }

        [Test]
        public void FillCountMatchesTheBoxVolume(){
            var chunk=new VoxelChunk(Allocator.TempJob);
            PointSet points=Boxes((new double3(0),new double3(8)));
            try{
                Fill(ref chunk,points,new double3(0));
                Assert.That(chunk.Count(),Is.EqualTo(16*16*16));
                Assert.That(chunk.Get(0,0,0)&&chunk.Get(15,15,15),Is.True);
                Assert.That(chunk.Get(16,0,0)||chunk.Get(0,16,0)||chunk.Get(0,0,16),Is.False);
            }finally{chunk.Dispose();points.Dispose();}
        }

        [Test]
        public void BoxesBiggerThanTheChunkAreClipped(){
            var chunk=new VoxelChunk(Allocator.TempJob);
            PointSet points=Boxes((new double3(-4),new double3(40)));
            try{
                Fill(ref chunk,points,new double3(0));
                Assert.That(chunk.Count(),Is.EqualTo(VoxelChunk.Cells));
            }finally{chunk.Dispose();points.Dispose();}
        }

        [Test]
        public void ABlockIsFilledWhenItsCenterIsInsideTheBox(){
            var chunk=new VoxelChunk(Allocator.TempJob);
            // 0.25〜0.75 の箱は、中心が 0.25 のブロック(0〜0.5)だけを埋める(中心が 0.75 のブロックは、最大の面なので含まない)。
            PointSet points=Boxes((new double3(0.25),new double3(0.75)));
            try{
                Fill(ref chunk,points,new double3(0));
                Assert.That(chunk.Count(),Is.EqualTo(1));
                Assert.That(chunk.Get(0,0,0),Is.True);
            }finally{chunk.Dispose();points.Dispose();}
        }

        [Test]
        public void SetAndGetAreSymmetric(){
            var chunk=new VoxelChunk(Allocator.TempJob);
            try{
                chunk.Set(31,0,5,true);chunk.Set(0,31,31,true);
                Assert.That(chunk.Count(),Is.EqualTo(2));
                Assert.That(chunk.Get(31,0,5)&&chunk.Get(0,31,31),Is.True);
                chunk.Set(31,0,5,false);
                Assert.That(chunk.Count(),Is.EqualTo(1));
                Assert.That(chunk.Get(31,0,5),Is.False);
            }finally{chunk.Dispose();}
        }

        private sealed class Mesh{
            public List<float3> Vertices=new List<float3>();
            public List<float3> Normals=new List<float3>();
            public List<int> Indices=new List<int>();
            public int Quads=>Vertices.Count/4;
        }

        /// <summary>chunks[0] が本体、1〜6 が -X・+X・-Y・+Y・-Z・+Z の隣(null なら空)。</summary>
        private static Mesh BuildMesh(params VoxelChunk?[] chunks){
            var bits=new NativeArray<ulong>(7*VoxelChunk.Words,Allocator.TempJob,NativeArrayOptions.ClearMemory);
            var vertices=new NativeList<float3>(64,Allocator.TempJob);
            var normals=new NativeList<float3>(64,Allocator.TempJob);
            var indices=new NativeList<int>(96,Allocator.TempJob);
            try{
                for(int i=0;i<chunks.Length;i++){chunks[i]?.CopyTo(bits,i);}
                new GreedyMeshJob{Bits=bits,BlockSize=(float)BlockSize,Vertices=vertices,Normals=normals,Indices=indices}.Run();
                var mesh=new Mesh();
                for(int i=0;i<vertices.Length;i++){mesh.Vertices.Add(vertices[i]);mesh.Normals.Add(normals[i]);}
                for(int i=0;i<indices.Length;i++){mesh.Indices.Add(indices[i]);}
                return mesh;
            }finally{bits.Dispose();vertices.Dispose();normals.Dispose();indices.Dispose();}
        }

        [Test]
        public void ASingleBlockHasSixFaces(){
            var chunk=new VoxelChunk(Allocator.TempJob);
            try{
                chunk.Set(5,6,7,true);
                Mesh mesh=BuildMesh(chunk);
                Assert.That(mesh.Quads,Is.EqualTo(6));
                Assert.That(mesh.Indices.Count,Is.EqualTo(36));
            }finally{chunk.Dispose();}
        }

        [Test]
        public void AFullChunkHasOnlyItsSixSidesAndANeighborHidesOne(){
            var chunk=new VoxelChunk(Allocator.TempJob);
            var neighbor=new VoxelChunk(Allocator.TempJob);
            try{
                for(int i=0;i<VoxelChunk.Words;i++){chunk.Bits[i]=ulong.MaxValue;neighbor.Bits[i]=ulong.MaxValue;}
                Assert.That(BuildMesh(chunk).Quads,Is.EqualTo(6));
                // +X(スロット 2)の隣が埋まっていれば、+X の面は出ない。
                Assert.That(BuildMesh(chunk,null,neighbor).Quads,Is.EqualTo(5));
            }finally{chunk.Dispose();neighbor.Dispose();}
        }

        [Test]
        public void MergedQuadsCoverExactlyTheExposedFacesAndAreWoundOutward(){
            var chunk=new VoxelChunk(Allocator.TempJob);
            var side=new VoxelChunk(Allocator.TempJob);
            try{
                ulong state=PcgHash.Mix(11);
                for(int z=0;z<32;z++){for(int y=0;y<32;y++){for(int x=0;x<32;x++){
                    ulong h=PcgHash.Hash(state,(ulong)x,(ulong)y,(ulong)z);
                    // 平らな面が多くなるよう、まとまった塊と、ばらけたブロックを混ぜる。
                    bool solid=(y<10)||(PcgHash.Below(h,100)<35&&(x/4+z/4)%2==0);
                    chunk.Set(x,y,z,solid);
                    side.Set(x,y,z,PcgHash.Below(PcgHash.Mix(h),100)<50);
                }}}
                Mesh mesh=BuildMesh(chunk,null,side);
                // 愚直な数え方: 埋まったブロックの、空の隣に向く面の数(+X の外は側のチャンク)。
                int exposed=0;
                int[][] dirs={new[]{1,0,0},new[]{-1,0,0},new[]{0,1,0},new[]{0,-1,0},new[]{0,0,1},new[]{0,0,-1}};
                for(int z=0;z<32;z++){for(int y=0;y<32;y++){for(int x=0;x<32;x++){
                    if(!chunk.Get(x,y,z)){continue;}
                    foreach(int[] d in dirs){
                        int nx=x+d[0],ny=y+d[1],nz=z+d[2];
                        bool neighborSolid;
                        if(nx>=32){neighborSolid=side.Get(0,ny,nz);}
                        else if(nx<0||ny<0||ny>=32||nz<0||nz>=32){neighborSolid=false;}
                        else{neighborSolid=chunk.Get(nx,ny,nz);}
                        if(!neighborSolid){exposed++;}
                    }
                }}}
                double area=0;
                for(int q=0;q<mesh.Quads;q++){
                    float3 p0=mesh.Vertices[q*4],p1=mesh.Vertices[q*4+1],p2=mesh.Vertices[q*4+2],p3=mesh.Vertices[q*4+3];
                    area+=math.length(p1-p0)*math.length(p3-p0)/(BlockSize*BlockSize);
                    float3 cross=math.cross(p1-p0,p2-p0);
                    Assert.That(math.dot(math.normalize(cross),mesh.Normals[q*4]),Is.EqualTo(1f).Within(1e-4f),"面の回り方が外向き");
                }
                Assert.That(area,Is.EqualTo(exposed).Within(1e-3),"まとめた面が覆う面積は、見える面の数と同じ");
                Assert.That(mesh.Quads,Is.LessThan(exposed),"まとめて、面の数が減る");
            }finally{chunk.Dispose();side.Dispose();}
        }
    }

    /// <summary>区画で切り取って出すモード(<see cref="SubdivideNode"/> の clipToRegion)。</summary>
    public sealed class ClippedRegionTests{
        private const uint NodeId=1;
        private static readonly GridLayout3D Layout=new GridLayout3D(4096);
        private static readonly GenerationKey Key=new GenerationKey(1,20261122);

        private static void WithBoxes(RegionId region,int extra,Action<PointSet> use,bool clip=true){
            var node=new SubdivideNode(NodeId,Layout,SubdivisionRules.Megastructure(),13,extra,500_000,clip);
            using var generator=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline);
            generator.Begin(Key,region,Layout.Bounds(region));
            Assert.That(generator.Step(),Is.EqualTo(PcgStatus.Ready),generator.FailureReason);
            use(generator.Points);
        }

        private static RegionId FindFilledRegion(int level){
            for(int z=-2;z<2;z++){for(int y=-2;y<2;y++){for(int x=-2;x<2;x++){
                RegionId region=Layout.Region(level,x,y,z);
                int count=0;
                WithBoxes(region,3,p=>count=p.Length);
                if(count>=30){return region;}
            }}}
            Assert.Fail("中身のある区画が見つかりません。");
            return default;
        }

        /// <summary>区画の子をたどり、箱がいちばん多い子を選んで、目的の分割数まで下る。</summary>
        private static RegionId Descend(RegionId region,int targetLevel){
            while(region.Level<targetLevel){
                RegionId best=Layout.Child(region,0);int bestCount=-1;
                for(int i=0;i<8;i++){
                    RegionId child=Layout.Child(region,i);
                    int count=0;
                    WithBoxes(child,3,p=>count=p.Length);
                    if(count>bestCount){best=child;bestCount=count;}
                }
                region=best;
            }
            return region;
        }

        [Test]
        public void ClippedBoxesStayInsideTheRegionAndDoNotOverlap(){
            RegionId region=Descend(FindFilledRegion(3),5);
            RegionBounds bounds=Layout.Bounds(region);
            WithBoxes(region,4,points=>{
                var min=new List<double3>();var max=new List<double3>();
                for(int i=0;i<points.Length;i++){
                    double3 half=(double3)points.Scale[i]*0.5;
                    min.Add(points.World[i]-half);max.Add(points.World[i]+half);
                    Assert.That(math.all(min[i]>=bounds.Min)&&math.all(max[i]<=bounds.Max),Is.True,"区画の外の箱");
                }
                for(int i=0;i<min.Count;i++){
                    for(int j=i+1;j<min.Count;j++){
                        Assert.That(math.any(max[i]<=min[j])||math.any(max[j]<=min[i]),Is.True,"箱が重なっています");
                    }
                }
            });
        }

        [Test]
        public void ARegionAndItsEightChildrenFillTheSameBlocks(){
            // 区画 R(クリップあり)の箱と、その 8 つの子の箱を、同じチャンクに塗ると、同じブロックが埋まる(区画の分け方によらない)。
            RegionId parent=Descend(FindFilledRegion(3),8);
            double3 origin=Layout.Bounds(parent).Min;
            var whole=new VoxelChunk(Allocator.TempJob);
            var parts=new VoxelChunk(Allocator.TempJob);
            try{
                WithBoxes(parent,5,p=>new VoxelFillJob{Chunk=whole,Points=p,Origin=origin,BlockSize=0.5}.Run());
                for(int i=0;i<8;i++){
                    WithBoxes(Layout.Child(parent,i),4,p=>new VoxelFillJob{Chunk=parts,Points=p,Origin=origin,BlockSize=0.5}.Run());
                }
                Assert.That(whole.Count(),Is.GreaterThan(0));
                Assert.That(parts.Count(),Is.EqualTo(whole.Count()));
                for(int i=0;i<VoxelChunk.Words;i++){Assert.That(parts.Bits[i],Is.EqualTo(whole.Bits[i]),"ブロックの食い違い(ワード "+i+")");}
            }finally{whole.Dispose();parts.Dispose();}
        }

        [Test]
        public void WithoutClippingBigBoxesAreOnlyOwnedByTheirCorner(){
            // クリップなし(既存の動き)では、区画より大きい箱は、最小の角を含む区画だけが出す。クリップありは、重なる区画のすべてが出す。
            RegionId parent=Descend(FindFilledRegion(3),5);
            int clipped=0,owned=0;
            for(int i=0;i<8;i++){
                WithBoxes(Layout.Child(parent,i),3,p=>clipped+=p.Length,true);
                WithBoxes(Layout.Child(parent,i),3,p=>owned+=p.Length,false);
            }
            Assert.That(clipped,Is.GreaterThanOrEqualTo(owned));
        }
    }
}
