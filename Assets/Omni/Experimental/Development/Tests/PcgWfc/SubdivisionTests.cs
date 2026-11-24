using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PcgWfc.Pcg;
using Unity.Collections;
using Unity.Mathematics;

namespace PcgWfc.Tests{
    public sealed class GridLayout3DTests{
        [Test]
        public void ParentOfChildIsSelfAlsoForNegativeIndices(){
            var layout=new GridLayout3D(100);
            RegionId id=layout.Region(3,-5,7,-1);
            for(int i=0;i<8;i++){
                RegionId child=layout.Child(id,i);
                Assert.That(layout.Parent(child),Is.EqualTo(id));
                Assert.That(GridLayout3D.ChildIndex(child),Is.EqualTo(i));
            }
        }

        [Test]
        public void NeighborsShareTheSameBoundary(){
            var layout=new GridLayout3D(3.7);
            RegionBounds a=layout.Bounds(layout.Region(5,-3,2,9)),b=layout.Bounds(layout.Region(5,-2,2,9));
            Assert.That(a.Max.x,Is.EqualTo(b.Min.x));
            RegionBounds c=layout.Bounds(layout.Region(5,-3,3,9));
            Assert.That(a.Max.y,Is.EqualTo(c.Min.y));
        }

        [Test]
        public void ChildrenTileTheParentExactly(){
            var layout=new GridLayout3D(4096);
            RegionId parent=layout.Region(2,-1,0,1);
            RegionBounds p=layout.Bounds(parent);
            double3 min=new double3(double.MaxValue),max=new double3(double.MinValue);
            for(int i=0;i<8;i++){RegionBounds c=layout.Bounds(layout.Child(parent,i));min=math.min(min,c.Min);max=math.max(max,c.Max);}
            Assert.That(min,Is.EqualTo(p.Min));Assert.That(max,Is.EqualTo(p.Max));
        }
    }

    public sealed class SubdivideNodeTests{
        private const uint NodeId=1;
        private static readonly GridLayout3D Layout=new GridLayout3D(4096);
        private static readonly GenerationKey Key=new GenerationKey(1,20261122);

        private struct Box:IEquatable<Box>{
            public ulong Id;public double3 Center;public float3 Size;public uint Level;public int Role;
            public bool Equals(Box other)=>Id==other.Id&&Center.Equals(other.Center)&&Size.Equals(other.Size)&&Level==other.Level&&Role==other.Role;
            public override bool Equals(object obj)=>obj is Box other&&Equals(other);
            public override int GetHashCode()=>Id.GetHashCode();
            public override string ToString()=>$"L{Level} r{Role} {Center} {Size} #{Id:X}";
        }

        private static List<Box> Generate(RegionId region,int extra,PcgExecutionMode mode=PcgExecutionMode.Inline,GenerationKey? key=null,int maxBoxes=200_000,SubdivisionRules rules=null){
            var node=new SubdivideNode(NodeId,Layout,rules??SubdivisionRules.Megastructure(),10,extra,maxBoxes);
            using var generator=new PcgGenerator(new PcgGraph(node),mode);
            generator.Begin(key??Key,region,Layout.Bounds(region));
            while(generator.Step()==PcgStatus.Pending){}
            Assert.That(generator.Status,Is.EqualTo(PcgStatus.Ready),generator.FailureReason);
            PointSet points=generator.Points;
            var boxes=new List<Box>();
            for(int i=0;i<points.Length;i++){boxes.Add(new Box{Id=points.StableId[i],Center=points.World[i],Size=points.Scale[i],Level=points.Rank[i],Role=points.Prototype[i]});}
            return boxes.OrderBy(b=>b.Id).ToList();
        }

        /// <summary>中身のある区画を探す(規則と鍵が決まれば、毎回同じ区画になる)。</summary>
        private static RegionId FindFilledRegion(int level,int minimumBoxes){
            for(int z=-2;z<2;z++){for(int y=-2;y<2;y++){for(int x=-2;x<2;x++){
                RegionId region=Layout.Region(level,x,y,z);
                if(Generate(region,3).Count>=minimumBoxes){return region;}
            }}}
            Assert.Fail("中身のある区画が見つかりません。");
            return default;
        }

        [Test]
        public void SplittingTheRegionGivesTheSameBoxes(){
            RegionId parent=FindFilledRegion(2,20);
            List<Box> whole=Generate(parent,4);
            var parts=new List<Box>();
            for(int i=0;i<8;i++){parts.AddRange(Generate(Layout.Child(parent,i),3));}
            Assert.That(parts.OrderBy(b=>b.Id).ToList(),Is.EqualTo(whole));
        }

        [Test]
        public void InlineAndWorkerGiveTheSameBoxes(){
            RegionId region=FindFilledRegion(2,20);
            Assert.That(Generate(region,4,PcgExecutionMode.Worker),Is.EqualTo(Generate(region,4,PcgExecutionMode.Inline)));
        }

        [Test]
        public void BoxesStayInsideTheRegionOrAreOwnedByItsCorner(){
            for(int z=-2;z<2;z++){for(int y=-2;y<2;y++){for(int x=-2;x<2;x++){
                RegionId region=Layout.Region(3,x,y,z);
                RegionBounds bounds=Layout.Bounds(region);
                foreach(Box box in Generate(region,3)){
                    double3 min=box.Center-(double3)box.Size*0.5,max=box.Center+(double3)box.Size*0.5;
                    if(box.Level>=region.Level){
                        Assert.That(math.all(min>=bounds.Min)&&math.all(max<=bounds.Max),Is.True,"区画の外の箱: "+region);
                    }else{
                        Assert.That(min,Is.EqualTo(bounds.Min),"大きな箱は、最小の角を含む区画だけが出す: "+region);
                    }
                }
            }}}
        }

        [Test]
        public void BoxesDoNotOverlap(){
            RegionId region=FindFilledRegion(2,20);
            List<Box> boxes=Generate(region,4);
            for(int i=0;i<boxes.Count;i++){
                for(int j=i+1;j<boxes.Count;j++){
                    double3 d=math.abs(boxes[i].Center-boxes[j].Center),limit=(double3)(boxes[i].Size+boxes[j].Size)*0.5;
                    Assert.That(math.any(d>=limit),Is.True,"箱が重なっています");
                }
            }
        }

        [Test]
        public void VersionChangesTheWorld(){
            RegionId region=FindFilledRegion(2,20);
            Assert.That(Generate(region,4,key:new GenerationKey(2,20261122)),Is.Not.EqualTo(Generate(region,4)));
        }

        [Test]
        public void TooManyBoxesFailsWithReason(){
            RegionId region=FindFilledRegion(2,20);
            var node=new SubdivideNode(NodeId,Layout,SubdivisionRules.Megastructure(),10,4,maxBoxes:3);
            using var generator=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline);
            generator.Begin(Key,region,Layout.Bounds(region));
            Assert.That(generator.Step(),Is.EqualTo(PcgStatus.Failed));
            Assert.That(generator.FailureReason,Does.Contain("上限"));
        }

        [Test]
        public void TwoDimensionalRegionIsRejected(){
            var node=new SubdivideNode(NodeId,Layout,SubdivisionRules.Megastructure(),10,1);
            using var generator=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline);
            var flat=new GridLayout2D(100);
            RegionId region=flat.Region(0,0,0);
            generator.Begin(Key,region,flat.Bounds(region));
            Assert.That(generator.Step(),Is.EqualTo(PcgStatus.Failed));
        }

        [Test]
        public void RulesWithZeroTotalAreRejected(){
            var rules=new SubdivisionRules(1,1).Add("空",0,SubdivisionKind.Empty,new[]{0},new[]{1});
            Assert.Throws<InvalidOperationException>(()=>rules.Allocate(Allocator.Temp).Dispose());
            Assert.Throws<ArgumentException>(()=>new SubdivisionRules(1,1).Add("割る",0,SubdivisionKind.Split,new[]{1},new[]{1}));
            Assert.Throws<ArgumentException>(()=>new SubdivisionRules(1,1).Add("役が範囲の外",0,SubdivisionKind.Split,new[]{1},new[]{1},new[]{new sbyte[]{1,-1,-1,-1,-1,-1,-1,-1}}));
            // 役 1 に規則が無いと、役 1 の重みの合計が 0 になる。
            var missing=new SubdivisionRules(2,1).Add("空",0,SubdivisionKind.Empty,new[]{1},new[]{1});
            Assert.Throws<InvalidOperationException>(()=>missing.Allocate(Allocator.Temp).Dispose());
        }

        [Test]
        public void DecideKeepsAtLeastOneChildAfterRemoval(){
            var rules=new SubdivisionRules(1,1).Add("瓦礫",0,SubdivisionKind.Split,new[]{1},new[]{1},new[]{new sbyte[]{0,0,-1,-1,-1,-1,-1,-1}},remove:7);
            SubdivisionTable table=rules.Allocate(Allocator.Temp);
            try{
                for(int i=0;i<200;i++){
                    Assert.That(table.Decide(PcgHash.Mix((ulong)i),0,2,i,-i,3,out bool whole,out ulong children),Is.True);
                    Assert.That(whole,Is.False);
                    int kept=0;
                    for(int c=0;c<8;c++){
                        int role=SubdivisionTable.ChildRole(children,c);
                        if(role>=0){kept++;Assert.That(c,Is.LessThan(2));}
                    }
                    Assert.That(kept,Is.EqualTo(1));
                }
            }finally{table.Dispose();}
        }

        [Test]
        public void VariantIgnoresAxesOutsideTheKey(){
            // 柱の候補(4 列)を X|Z で選ぶと、y だけが違う箱は同じ列を選ぶ。
            sbyte[] Column(int a,int b){var c=new sbyte[8];for(int i=0;i<8;i++){c[i]=(sbyte)(((i&1)==a&&((i>>2)&1)==b)?0:-1);}return c;}
            var rules=new SubdivisionRules(1,1).Add("柱",0,SubdivisionKind.Split,new[]{1},new[]{1},new[]{Column(0,0),Column(1,0),Column(0,1),Column(1,1)},SubdivisionKey.X|SubdivisionKey.Z);
            SubdivisionTable table=rules.Allocate(Allocator.Temp);
            try{
                ulong state=PcgHash.Mix(7);
                var seen=new HashSet<ulong>();
                for(long x=0;x<8;x++){
                    table.Decide(state,0,4,x,0,3,out _,out ulong first);
                    seen.Add(first);
                    for(long y=-5;y<5;y++){
                        table.Decide(state,0,4,x,y,3,out _,out ulong other);
                        Assert.That(other,Is.EqualTo(first));
                    }
                }
                Assert.That(seen.Count,Is.GreaterThan(1),"x が違えば、違う列も選ばれる");
            }finally{table.Dispose();}
        }

        [Test]
        public void MegastructureRulesAllocate(){
            SubdivisionRules.Megastructure().Allocate(Allocator.Temp).Dispose();
        }
    }

    /// <summary>Whole の箱の表面を割り続ける細部(<see cref="SubdivisionRules.Surface"/>)。</summary>
    public sealed class SurfaceDetailTests{
        private const uint NodeId=1;
        private static readonly GridLayout3D Layout=new GridLayout3D(16);
        private static readonly GenerationKey Key=new GenerationKey(1,7);
        private const int MaxDivision=4;

        private struct Box:IEquatable<Box>{
            public ulong Id;public double3 Min,Max;
            public bool Equals(Box other)=>Id==other.Id&&Min.Equals(other.Min)&&Max.Equals(other.Max);
            public override bool Equals(object obj)=>obj is Box other&&Equals(other);
            public override int GetHashCode()=>Id.GetHashCode();
            public override string ToString()=>$"{Min}-{Max} #{Id:X}";
        }

        /// <summary>分割数 0 の箱が必ず Whole になる規則。表面の割合は 1 つの帯だけ。</summary>
        private static SubdivisionRules WholeOnly(int levels,int corner,int edge,int face,int groove)=>
            new SubdivisionRules(1,1).Add("面",0,SubdivisionKind.Whole,new[]{1},new[]{1}).Surface(levels,new[]{corner},new[]{edge},new[]{face},new[]{groove});

        private static List<Box> Generate(SubdivisionRules rules,RegionId region,int extra){
            var node=new SubdivideNode(NodeId,Layout,rules,MaxDivision,extra);
            using var generator=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline);
            generator.Begin(Key,region,Layout.Bounds(region));
            Assert.That(generator.Step(),Is.EqualTo(PcgStatus.Ready),generator.FailureReason);
            PointSet points=generator.Points;
            var boxes=new List<Box>();
            for(int i=0;i<points.Length;i++){
                double3 half=(double3)points.Scale[i]*0.5;
                boxes.Add(new Box{Id=points.StableId[i],Min=points.World[i]-half,Max=points.World[i]+half});
            }
            return boxes.OrderBy(b=>b.Id).ToList();
        }

        private static double Volume(Box b){double3 s=b.Max-b.Min;return s.x*s.y*s.z;}

        private static void AssertNoOverlap(List<Box> boxes){
            for(int i=0;i<boxes.Count;i++){
                for(int j=i+1;j<boxes.Count;j++){
                    bool apart=math.any(boxes[i].Max<=boxes[j].Min)||math.any(boxes[j].Max<=boxes[i].Min);
                    Assert.That(apart,Is.True,"箱が重なっています: "+boxes[i]+" と "+boxes[j]);
                }
            }
        }

        [Test]
        public void WithoutSurfaceTheWholeBoxStaysOneBox(){
            var rules=new SubdivisionRules(1,1).Add("面",0,SubdivisionKind.Whole,new[]{1},new[]{1});
            List<Box> boxes=Generate(rules,Layout.Region(0,0,0,0),4);
            Assert.That(boxes.Count,Is.EqualTo(1));
            Assert.That(Volume(boxes[0]),Is.EqualTo(16.0*16*16));
        }

        [Test]
        public void SurfaceWithoutCutsKeepsTheWholeBoxAsOneBox(){
            // 削る所が無ければ、割っても形は同じなので、1 つの箱のまま出す。
            List<Box> boxes=Generate(WholeOnly(3,0,0,0,0),Layout.Region(0,0,0,0),4);
            Assert.That(boxes.Count,Is.EqualTo(1));
            Assert.That(Volume(boxes[0]),Is.EqualTo(16.0*16*16));
        }

        [Test]
        public void SurfaceCutsFillTheRestOfTheWholeBox(){
            // 削った所を除き、すき間なく、重ならずに埋める。削らない子孫しか無い箱は、まとめて 1 つ。
            List<Box> boxes=Generate(WholeOnly(4,0,0,20,0),Layout.Region(0,0,0,0),4);
            AssertNoOverlap(boxes);
            Assert.That(boxes.Count,Is.GreaterThan(8),"表面が割られている");
            foreach(Box b in boxes){Assert.That(math.all(b.Min>=0)&&math.all(b.Max<=16),Is.True,"Whole の箱の外: "+b);}
            // 面のえぐれ 1 つは、1 辺 s の箱の外側の半分(s^3/2)を削る。削られた量は、半分の大きさの箱の数で数える。
            double cut=16.0*16*16-boxes.Sum(Volume);
            double halves=boxes.Where(b=>{double3 s=b.Max-b.Min;return math.cmin(s)*2==math.cmax(s);}).Sum(b=>Volume(b));
            Assert.That(cut,Is.EqualTo(halves),"削った量は、残した半分の箱と同じ");
        }

        [Test]
        public void SurfaceCutsLeaveNoHiddenVoid(){
            // 0.5 m の格子に塗り、外から空気をたどる。Whole の箱の中のすき間は、すべて外とつながっている(中身の空洞が見えない)。
            List<Box> boxes=Generate(WholeOnly(4,500,400,200,200),Layout.Region(0,0,0,0),4);
            AssertNoOverlap(boxes);
            const int N=32,P=N+2;
            var solid=new bool[P,P,P];
            foreach(Box b in boxes){
                int3 lo=(int3)(b.Min*2),hi=(int3)(b.Max*2);
                Assert.That(math.all((double3)lo==b.Min*2)&&math.all((double3)hi==b.Max*2),Is.True,"箱の角は 0.5 m の格子の上: "+b);
                Assert.That(math.all(lo>=0)&&math.all(hi<=N),Is.True,"Whole の箱の外: "+b);
                for(int z=lo.z;z<hi.z;z++){for(int y=lo.y;y<hi.y;y++){for(int x=lo.x;x<hi.x;x++){solid[x+1,y+1,z+1]=true;}}}
            }
            var reached=new bool[P,P,P];
            var queue=new Queue<int3>();
            queue.Enqueue(new int3(0,0,0));reached[0,0,0]=true;
            int3[] steps={new int3(1,0,0),new int3(-1,0,0),new int3(0,1,0),new int3(0,-1,0),new int3(0,0,1),new int3(0,0,-1)};
            while(queue.Count>0){
                int3 v=queue.Dequeue();
                foreach(int3 s in steps){
                    int3 n=v+s;
                    if(math.any(n<0)||math.any(n>=P)||reached[n.x,n.y,n.z]||solid[n.x,n.y,n.z]){continue;}
                    reached[n.x,n.y,n.z]=true;queue.Enqueue(n);
                }
            }
            int empty=0,hidden=0;
            for(int z=1;z<=N;z++){for(int y=1;y<=N;y++){for(int x=1;x<=N;x++){
                if(solid[x,y,z]){continue;}
                empty++;
                if(!reached[x,y,z]){hidden++;}
            }}}
            Assert.That(empty,Is.GreaterThan(0),"欠けと溝で削られている");
            Assert.That(hidden,Is.EqualTo(0),"外とつながらない空洞があります");
            Assert.That(solid[N/2,N/2,N/2]&&solid[N/2+1,N/2+1,N/2+1],Is.True,"中身は埋まっている");
        }

        [Test]
        public void SplittingTheRegionGivesTheSameSurfaceBoxes(){
            // Whole の箱(分割数 0)を、1 つの区画・8 つの区画・64 の区画で作っても同じ。後の 2 つは、祖先が Whole の区画になる。
            SubdivisionRules rules=WholeOnly(4,300,200,50,100);
            List<Box> whole=Generate(rules,Layout.Region(0,0,0,0),4);
            var eight=new List<Box>();
            var sixtyFour=new List<Box>();
            for(int i=0;i<8;i++){
                RegionId child=Layout.Child(Layout.Region(0,0,0,0),i);
                eight.AddRange(Generate(rules,child,3));
                for(int j=0;j<8;j++){sixtyFour.AddRange(Generate(rules,Layout.Child(child,j),2));}
            }
            Assert.That(eight.OrderBy(b=>b.Id).ToList(),Is.EqualTo(whole));
            Assert.That(sixtyFour.OrderBy(b=>b.Id).ToList(),Is.EqualTo(whole));
        }

        [Test]
        public void SurfaceRejectsBadRates(){
            var rules=new SubdivisionRules(1,2);
            Assert.Throws<ArgumentException>(()=>rules.Surface(2,new[]{0},new[]{0,0},new[]{0,0},new[]{0,0}));
            Assert.Throws<ArgumentOutOfRangeException>(()=>rules.Surface(2,new[]{0,1001},new[]{0,0},new[]{0,0},new[]{0,0}));
            Assert.Throws<ArgumentOutOfRangeException>(()=>rules.Surface(0,new[]{0,0},new[]{0,0},new[]{0,0},new[]{0,0}));
        }
    }

    public sealed class BoxSurfaceTests{
        private static readonly GridLayout3D Layout=new GridLayout3D(16);

        private static List<BoxFace> Faces(params (int level,long x,long y,long z)[] boxes){
            var points=new PointSet(8,Allocator.Temp);
            try{
                foreach(var b in boxes){
                    double size=Layout.RegionSize(b.level);
                    points.Add(new double3((b.x+0.5)*size,(b.y+0.5)*size,(b.z+0.5)*size),float3.zero,(uint)b.level,(ulong)points.Length);
                    points.Scale[points.Length-1]=new float3((float)size);
                }
                var faces=new List<BoxFace>();
                BoxSurface.CollectFaces(Layout,points,faces);
                return faces;
            }finally{points.Dispose();}
        }

        [Test]
        public void SingleBoxHasSixFaces(){
            Assert.That(Faces((2,0,0,0)).Count,Is.EqualTo(6));
        }

        [Test]
        public void TouchingBoxesHideTheSharedFaces(){
            Assert.That(Faces((2,0,0,0),(2,1,0,0)).Count,Is.EqualTo(10));
            Assert.That(Faces((2,0,0,0),(2,1,1,0)).Count,Is.EqualTo(12));
        }

        [Test]
        public void SmallBoxAgainstBigBoxHidesOnlyTheSmallFace(){
            // 分割数 1 の箱(0,0,0) の +x 側に、分割数 2 の箱(2,0,0) が接する。
            List<BoxFace> faces=Faces((1,0,0,0),(2,2,0,0));
            Assert.That(faces.Count,Is.EqualTo(11));
            Assert.That(faces.Count(f=>f.Level==2&&f.Direction==1),Is.EqualTo(0),"小さい箱の -x の面は隠れる");
            Assert.That(faces.Count(f=>f.Level==1&&f.Direction==0),Is.EqualTo(1),"大きい箱の +x の面は残る");
        }

        [Test]
        public void PartialBoxNeitherHidesNorIsHidden(){
            var points=new PointSet(4,Allocator.Temp);
            try{
                double size=Layout.RegionSize(2);
                points.Add(new double3(0.5*size),float3.zero,2,0);points.Scale[0]=new float3((float)size);
                // 隣の升目(1,0,0)に、半分の厚さの囲む箱。
                points.Add(new double3(1.25*size,0.5*size,0.5*size),float3.zero,2,1);points.Scale[1]=new float3((float)(size*0.5),(float)size,(float)size);
                var faces=new List<BoxFace>();
                BoxSurface.CollectFaces(Layout,points,faces);
                Assert.That(faces.Count,Is.EqualTo(12));
            }finally{points.Dispose();}
        }

        [Test]
        public void FacesAreWoundOutward(){
            foreach(BoxFace face in Faces((0,0,0,0))){
                var v=new List<float3>();var n=new List<float3>();var idx=new List<int>();
                BoxSurface.AppendFace(face,double3.zero,v,n,idx);
                Assert.That(v.Count,Is.EqualTo(4));Assert.That(idx.Count,Is.EqualTo(6));
                for(int t=0;t<6;t+=3){
                    float3 a=v[idx[t]],b=v[idx[t+1]],c=v[idx[t+2]];
                    // Unity の RecalculateNormals と同じ向き(cross(b-a, c-a))が、外向きの法線と一致する。
                    float3 normal=math.normalize(math.cross(b-a,c-a));
                    Assert.That(math.dot(normal,n[0]),Is.GreaterThan(0.999f),"面の向き "+face.Direction);
                }
                float3 center=(v[0]+v[1]+v[2]+v[3])*0.25f;
                Assert.That(math.dot(center-new float3(8),n[0]),Is.GreaterThan(0f),"面は箱の外側にある");
            }
        }
    }
}
