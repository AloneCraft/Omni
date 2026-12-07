using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;

namespace Omni.Earth2.Tests{
    /// <summary>
    /// Earth2 の区画の選び方(Earth2Quadtree)の決まりを確かめる。
    /// 選んだ区画が球を重ならずに覆うこと、隣どうしの段の差が 1 までのこと、細かさの境目で「細かい側は寄せ終わり・粗い側はまだ寄せていない」こと
    /// (これが成り立てば、頂点シェーダーの寄せ方で境目にすき間が出ない)、囲む球が全部の頂点を含むこと、三角形の向き、float で作る位置の精度。
    /// </summary>
    public sealed class Earth2QuadtreeTests{
        private const double Radius=6371000.0;

        private static Earth2SelectionSettings Settings(double split=3,int maxLevel=20,bool skipHorizon=true)=>
            new Earth2SelectionSettings{Radius=Radius,SplitDistance=split,MaxLevel=maxLevel,SkipHorizonCulling=skipHorizon};

        private static double3 EyeAt(double latitude,double longitude,double altitude){
            double la=math.radians(latitude),lo=math.radians(longitude);
            return new double3(math.cos(la)*math.cos(lo),math.sin(la),math.cos(la)*math.sin(lo))*(Radius+altitude);
        }

        private static Earth2Tile[] Select(in Earth2SelectionSettings settings,double3 eye,out Earth2SelectionStats stats,int capacity=32768){
            var tiles=new Earth2Tile[capacity];
            var stack=new int4[Earth2Quadtree.StackLength(settings.MaxLevel)];
            int count=Earth2Quadtree.Select(in settings,eye,null,double3x3.identity,tiles,stack,out stats);
            Array.Resize(ref tiles,count);
            return tiles;
        }

        private static long Key(int face,int level,long x,long y)=>((long)face<<61)|((long)level<<56)|(x<<28)|y;

        // 方向から面と uv を求める(長さの最も大きい軸の面)。
        private static void FaceUv(double3 d,out int face,out double u,out double v){
            face=0;double best=double.MinValue;
            for(int f=0;f<6;f++){double t=math.dot(d,Earth2Quadtree.FaceNormal(f));if(t>best){best=t;face=f;}}
            u=math.dot(d,Earth2Quadtree.FaceU(face))/best;v=math.dot(d,Earth2Quadtree.FaceV(face))/best;
        }

        // その方向の点を含む、選んだ区画の段(無ければ −1)。
        private static int LeafLevelAt(HashSet<long> leaves,int maxLevel,double3 direction){
            FaceUv(direction,out int face,out double u,out double v);
            for(int level=0;level<=maxLevel;level++){
                double size=Earth2Quadtree.TileUvSize(level);
                long cells=1L<<level;
                long x=Math.Clamp((long)Math.Floor((u+1)/size),0,cells-1),y=Math.Clamp((long)Math.Floor((v+1)/size),0,cells-1);
                if(leaves.Contains(Key(face,level,x,y))){return level;}
            }
            return -1;
        }

        private static readonly object[] Eyes={
            new object[]{"space",20.0,0.0,2.0e7},
            new object[]{"orbit",30.0,-90.0,4.0e5},
            new object[]{"high",46.4,9.9,4.0e4},
            new object[]{"mid",46.4,9.9,5.0e3},
            new object[]{"low",46.4,9.9,300.0},
            new object[]{"ground",46.4,9.9,2.0},
            // 立方体の角と辺の近く(面の境で段が変わる所)
            new object[]{"corner",35.2643897,45.0,50.0},
            new object[]{"edge",0.0,45.0,10.0},
        };

        [TestCaseSource(nameof(Eyes))]
        public void TilesCoverSphereOnceAndNeighboursDifferByAtMostOneLevel(string name,double latitude,double longitude,double altitude){
            // 既定の倍率 2(Earth2Surface)と 3 の両方で確かめる
            foreach(double split in new[]{2.0,3.0}){CheckCoverage(name+" split="+split,Settings(split),latitude,longitude,altitude);}
        }

        private static void CheckCoverage(string name,Earth2SelectionSettings settings,double latitude,double longitude,double altitude){
            Assert.IsNull(Earth2Quadtree.Validate(in settings));
            double3 eye=EyeAt(latitude,longitude,altitude);
            Earth2Tile[] tiles=Select(in settings,eye,out Earth2SelectionStats stats);
            Assert.IsFalse(stats.Overflow,name+": 入れ物が足りない");
            // 重ならずに覆う: 面ごとの uv の面積の合計が、面 6 枚分(段 l の区画は 4^−l)。重なりは鍵の重複と、祖先が選ばれていないことで見る。
            var leaves=new HashSet<long>();
            double area=0;
            foreach(Earth2Tile tile in tiles){
                Assert.IsTrue(leaves.Add(Key(tile.Face,tile.Level,tile.X,tile.Y)),name+": 同じ区画が 2 回");
                area+=Math.Pow(0.25,tile.Level);
            }
            foreach(Earth2Tile tile in tiles){
                for(int level=0;level<tile.Level;level++){
                    int shift=tile.Level-level;
                    Assert.IsFalse(leaves.Contains(Key(tile.Face,level,tile.X>>shift,tile.Y>>shift)),name+": 祖先と子が両方選ばれた");
                }
            }
            Assert.AreEqual(6.0,area,1e-9,name+": 球を覆っていない");
            CheckEdges(name,in settings,eye,tiles,leaves);
            TestContext.WriteLine(name+": tiles="+tiles.Length+" deepest="+stats.DeepestLevel+" visited="+stats.Visited);
        }

        /// <summary>
        /// 区画の縁の点ごとに、外側の隣の区画の段を調べる。段の差は 1 まで。粗い隣との境目では、
        /// 縁の点の目からの距離が、細かい側の寄せ終わり以上で、粗い側の寄せ始めより近い(細かい側は粗い格子に一致し、粗い側は自分の格子のまま)。
        /// </summary>
        private static void CheckEdges(string name,in Earth2SelectionSettings settings,double3 eye,Earth2Tile[] tiles,HashSet<long> leaves){
            const int Samples=16;
            int coarseEdges=0;
            foreach(Earth2Tile tile in tiles){
                double size=Earth2Quadtree.TileUvSize(tile.Level);
                double u0=-1+tile.X*size,v0=-1+tile.Y*size;
                Earth2Quadtree.MorphRange(in settings,tile.Level,out double fineStart,out double fineEnd);
                for(int edge=0;edge<4;edge++){
                    for(int s=0;s<=Samples;s++){
                        double t=(double)s/Samples;
                        double u=edge==0?u0:edge==1?u0+size:u0+t*size;
                        double v=edge==2?v0:edge==3?v0+size:v0+t*size;
                        double2 outward=edge==0?new double2(-1,0):edge==1?new double2(1,0):edge==2?new double2(0,-1):new double2(0,1);
                        // 縁から少し外(隣の区画の中)の方向。角は隣が 2 つあるので、角の点は辺の内側寄りにずらして 1 つの隣だけを見る。
                        double inset=s==0?1e-3:s==Samples?-1e-3:0;
                        double2 along=edge<2?new double2(0,1):new double2(1,0);
                        double2 probe=new double2(u,v)+outward*(size*1e-4)+along*(size*inset);
                        double3 direction=math.normalize(Earth2Quadtree.CubePoint(tile.Face,probe.x,probe.y));
                        int neighbour=LeafLevelAt(leaves,settings.MaxLevel,direction);
                        Assert.GreaterOrEqual(neighbour,0,name+": 隣が無い");
                        Assert.LessOrEqual(Math.Abs(neighbour-tile.Level),1,name+": 隣との段の差が 2 以上 (段 "+tile.Level+" と "+neighbour+")");
                        if(neighbour!=tile.Level-1){continue;}
                        coarseEdges++;
                        double distance=math.distance(eye,Earth2Quadtree.SpherePoint(tile.Face,u,v,settings.Radius));
                        Earth2Quadtree.MorphRange(in settings,neighbour,out double coarseStart,out _);
                        Assert.GreaterOrEqual(distance,fineEnd,name+": 細かい側が境目で寄せ終わっていない (段 "+tile.Level+")");
                        Assert.Less(distance,coarseStart,name+": 粗い側が境目で寄せ始めている (段 "+neighbour+")");
                    }
                }
            }
            TestContext.WriteLine(name+": coarse edge samples="+coarseEdges);
        }

        [Test]
        public void BoundsContainEveryVertexAndStayWithinTheAssumedRatio(){
            var random=new System.Random(20261122);
            for(int level=0;level<=20;level+=2){
                for(int n=0;n<24;n++){
                    int face=random.Next(6);
                    long cells=1L<<level;
                    // 面の中央・縁・角を含める
                    int x=(int)(n%3==0?0:n%3==1?cells-1:(long)(random.NextDouble()*cells));
                    int y=(int)(n%4==0?0:n%4==1?cells-1:(long)(random.NextDouble()*cells));
                    Earth2Quadtree.TileBounds(face,level,x,y,Radius,0,0,out double3 center,out double bound);
                    double size=Earth2Quadtree.TileUvSize(level);
                    double u0=-1+x*size,v0=-1+y*size;
                    for(int j=0;j<=Earth2Quadtree.GridCells;j+=4){
                        for(int i=0;i<=Earth2Quadtree.GridCells;i+=4){
                            double3 p=Earth2Quadtree.SpherePoint(face,u0+i*size/Earth2Quadtree.GridCells,v0+j*size/Earth2Quadtree.GridCells,Radius);
                            Assert.LessOrEqual(math.distance(p,center),bound,"頂点が囲む球の外 level="+level);
                        }
                    }
                    Assert.LessOrEqual(bound,Earth2Quadtree.BoundToSize*Earth2Quadtree.NominalSize(Radius,level),"囲む球が想定の比を超えた level="+level);
                }
            }
        }

        [Test]
        public void MorphStartsAfterSplitAndEndsBeforeTwiceTheSplit(){
            for(double split=Earth2Quadtree.MinimumSplitDistance;split<=8;split+=0.5){
                Earth2Quadtree.MorphRatios(split,out double start,out double end);
                Assert.Less(start,end,"split="+split);
                Assert.Less(end,2*split,"split="+split);
                Assert.GreaterOrEqual(start,split+2*Earth2Quadtree.BoundToSize,"split="+split);
            }
            Assert.IsNotNull(Earth2Quadtree.Validate(new Earth2SelectionSettings{Radius=Radius,SplitDistance=1.5,MaxLevel=10}));
        }

        [Test]
        public void GridTrianglesFaceOutwardOnEveryFace(){
            // 格子の最初の三角形 (0,0),(0,1),(1,0)。Unity は Cross(p1 − p0, p2 − p0) が表の側を向く(時計回りが表)。
            for(int face=0;face<6;face++){
                double step=0.01;
                double3 p0=Earth2Quadtree.SpherePoint(face,0,0,1),p1=Earth2Quadtree.SpherePoint(face,0,step,1),p2=Earth2Quadtree.SpherePoint(face,step,0,1);
                Assert.Greater(math.dot(math.cross(p1-p0,p2-p0),p0),0,"face="+face);
            }
            UnityEngine.Mesh grid=Earth2TerrainDraw.CreateGrid();
            try{
                int[] indices=grid.GetIndices(0);
                Assert.AreEqual(0,indices[0]);Assert.AreEqual(Earth2Quadtree.GridCells+1,indices[1]);Assert.AreEqual(1,indices[2]);
                int n=Earth2Quadtree.GridCells;
                Assert.AreEqual(n*n*6+4*n*6,indices.Length,"格子とすその三角形の数");
                // すその三角形(格子の後ろ)は、格子の平面で表が区画の外を向く(外から見る向きは −Z、下は +Z)。
                UnityEngine.Vector3[] v=grid.vertices;
                var center=new UnityEngine.Vector3(n*0.5f,n*0.5f,0);
                for(int t=n*n*6;t<indices.Length;t+=3){
                    UnityEngine.Vector3 p0=v[indices[t]],p1=v[indices[t+1]],p2=v[indices[t+2]];
                    UnityEngine.Vector3 mid=(p0+p1+p2)/3f-center;mid.z=0;
                    Assert.Greater(UnityEngine.Vector3.Dot(UnityEngine.Vector3.Cross(p1-p0,p2-p0),mid),0f,"すその三角形 "+t);
                }
            }finally{UnityEngine.Object.DestroyImmediate(grid);}
        }

        [Test]
        public void FrustumAndHorizonCullingDropTilesButKeepTheViewedOnes(){
            Earth2SelectionSettings settings=Settings(skipHorizon:false);
            double3 eye=EyeAt(46.4,9.9,2.0);
            Earth2Tile[] culled=Select(in settings,eye,out Earth2SelectionStats stats);
            Earth2Tile[] all=Select(Settings(),eye,out _);
            Assert.Greater(stats.HorizonCulled,0);
            Assert.Less(culled.Length,all.Length);
            // 目の真下の点を含む区画は残る
            var leaves=new HashSet<long>();
            foreach(Earth2Tile tile in culled){leaves.Add(Key(tile.Face,tile.Level,tile.X,tile.Y));}
            Assert.AreEqual(settings.MaxLevel,LeafLevelAt(leaves,settings.MaxLevel,math.normalize(eye)));
        }

        [Test]
        public void OverflowIsReportedWhenTheContainerIsTooSmall(){
            Earth2SelectionSettings settings=Settings();
            Select(in settings,EyeAt(0,0,2),out Earth2SelectionStats stats,64);
            Assert.IsTrue(stats.Overflow);
            Assert.AreEqual(64,stats.Selected);
        }

        /// <summary>
        /// シェーダーと同じ式(Earth2Height.hlsl の Earth2SphereOffset と寄せる前の位置)を float で計算し、倍精度の正しい位置と比べる。
        /// 地上 2 m の細かい区画で 1 mm 未満、遠くの区画では距離の 1e-6 倍未満。隣の区画と共有する縁の点も同じ精度で一致する。
        /// </summary>
        [Test]
        public void FloatVertexPositionsMatchDoublePrecision(){
            Earth2SelectionSettings settings=Settings(skipHorizon:false);
            double3 eye=EyeAt(46.4,9.9,2.0);
            Earth2Tile[] tiles=Select(in settings,eye,out _);
            var data=new float4[tiles.Length*3];
            double worstNear=0,worstFar=0;
            for(int t=0;t<tiles.Length;t++){
                Earth2Quadtree.WriteInstance(in settings,in tiles[t],eye,data,t);
                double size=Earth2Quadtree.TileUvSize(tiles[t].Level);
                double u0=-1+tiles[t].X*size,v0=-1+tiles[t].Y*size;
                for(int j=0;j<=Earth2Quadtree.GridCells;j+=8){
                    for(int i=0;i<=Earth2Quadtree.GridCells;i+=8){
                        float3 p=ShaderPoint(data,t,new float2(i,j),(float)settings.Radius);
                        double3 exact=Earth2Quadtree.SpherePoint(tiles[t].Face,u0+i*size/Earth2Quadtree.GridCells,v0+j*size/Earth2Quadtree.GridCells,Radius)-eye;
                        double error=math.distance(new double3(p.x,p.y,p.z),exact);
                        double distance=math.length(exact);
                        if(distance<100){worstNear=Math.Max(worstNear,error);}else{worstFar=Math.Max(worstFar,error/distance);}
                    }
                }
            }
            TestContext.WriteLine("worst near(m)="+worstNear+" worst far(relative)="+worstFar);
            Assert.Less(worstNear,1e-3);
            Assert.Less(worstFar,1e-6);
        }

        private static readonly float3[] FaceU={new float3(0,0,1),new float3(0,0,-1),new float3(1,0,0),new float3(1,0,0),new float3(-1,0,0),new float3(1,0,0)};
        private static readonly float3[] FaceV={new float3(0,1,0),new float3(0,1,0),new float3(0,0,1),new float3(0,0,-1),new float3(0,1,0),new float3(0,1,0)};

        // Earth2Height.hlsl の Earth2TilePoint を float で写したもの。
        private static float3 ShaderPoint(float4[] data,int tile,float2 g,float radius){
            float4 a=data[tile*3],b=data[tile*3+1],c=data[tile*3+2];
            int face=(int)(c.y+0.5f);
            float2 d=(g-32f)*a.w;
            float3 delta=d.x*FaceU[face]+d.y*FaceV[face];
            float3 center=b.xyz;
            float3 q=center+delta;
            float lq=math.sqrt(math.dot(q,q)),lc=math.sqrt(math.dot(center,center));
            float change=-(2f*math.dot(center,delta)+math.dot(delta,delta))/((lc+lq)*lq*lc);
            return a.xyz+radius*(delta/lq+center*change);
        }
    }
}
