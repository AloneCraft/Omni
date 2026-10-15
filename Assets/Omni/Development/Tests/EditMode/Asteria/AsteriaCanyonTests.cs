using System;
using System.IO;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>メガキャニオンの段（AsteriaLayout.CanyonTreadDepth）・地形（CanyonTerrainDepth）・経路（CanyonPoint）と近景の形（AsteriaCanyonModel）が、寸法表と設計図 S07 の約束どおりであることを確かめます。</summary>
    public sealed class AsteriaCanyonTests{
        private AsteriaLayout layout;

        [SetUp]
        public void Load(){
            this.layout=new AsteriaLayout(AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath)));
        }

        /// <summary>段の数・高さ・奥行きは寸法表から: 深さ 5,000 m ÷ 250 m = 20 段、(10,000 − 2,000) ÷ 20 = 400 m。</summary>
        [Test]
        public void TerraceDimensionsFollowTheTable(){
            Assert.That(this.layout.CanyonSteps,Is.EqualTo(20));
            Assert.That(this.layout.CanyonStep,Is.EqualTo(250));
            Assert.That(this.layout.CanyonRun,Is.EqualTo(400).Within(1e-9));
        }

        /// <summary>設計の段（設計図 S07）: 縁で最初の段の壁が垂直に下がり、段の上は一定、谷底は 5,000 m。</summary>
        [Test]
        public void TreadsAreFlatWithVerticalRisers(){
            double half=this.layout.CanyonHalfWidth,run=this.layout.CanyonRun;
            Assert.That(this.layout.CanyonTreadDepth(half+1),Is.EqualTo(0),"縁の外");
            Assert.That(this.layout.CanyonTreadDepth(half-1e-6),Is.EqualTo(250),"縁のすぐ内側は最初の段");
            for(int k=0;k<this.layout.CanyonSteps;k++){
                Assert.That(this.layout.CanyonTreadDepth(half-k*run-1e-6),Is.EqualTo(250*(k+1)),"段 "+k+" の手前");
                Assert.That(this.layout.CanyonTreadDepth(half-(k+1)*run+1e-6),Is.EqualTo(250*(k+1)),"段 "+k+" の奥");
            }
            Assert.That(this.layout.CanyonTreadDepth(0),Is.EqualTo(5000),"谷底の中心");
            Assert.That(this.layout.CanyonTreadDepth(this.layout.CanyonFloorHalfWidth-1),Is.EqualTo(5000),"谷底の縁");
        }

        /// <summary>
        /// 地形（地表 LOD）は、どの段の踏み面よりも CanyonTerrainClearance 以上低い（近景の段のメッシュが地形に埋もれない）。
        /// 段の壁のふもと（段の下の角）でその深さ + 余分（縁で CanyonTerrainRimExtra、谷底へ向かって 0）、谷底は余分なし。縁の壁の下の斜面の外では 0。
        /// </summary>
        [Test]
        public void TerrainStaysBelowTheTreads(){
            double half=this.layout.CanyonHalfWidth,run=this.layout.CanyonRun,clearance=AsteriaLayout.CanyonTerrainClearance;
            // 縁の壁の内側の面から縁まで（最初の段のメッシュが壁の下へ延びる所）は、最初の段より下
            for(double fromRim=-AsteriaLayout.CanyonRimWallGap;fromRim<=0;fromRim+=0.5){
                Assert.That(this.layout.CanyonTerrainDepth(half-fromRim),Is.GreaterThanOrEqualTo(250+clearance-1e-6),"縁から "+fromRim+" m");
            }
            for(double fromRim=0.5;fromRim<=half;fromRim+=0.5){
                double terrain=this.layout.CanyonTerrainDepth(half-fromRim);
                double tread=this.layout.CanyonTreadDepth(half-fromRim);
                Assert.That(terrain,Is.GreaterThanOrEqualTo(tread+clearance-1e-6),"縁から "+fromRim+" m");
            }
            // 縁の壁の外では掘らない
            Assert.That(this.layout.CanyonTerrainDepth(this.layout.CanyonTerrainHalfWidth+1),Is.EqualTo(0));
            int steps=this.layout.CanyonSteps;
            for(int k=1;k<steps;k++){
                // 段の壁 k のふもと（踏み面 k の縁の側）
                double extra=AsteriaLayout.CanyonTerrainRimExtra*(steps-1-k)/(steps-1);
                Assert.That(this.layout.CanyonTerrainDepth(half-k*run),Is.EqualTo(250*(k+1)+clearance+extra).Within(1e-6),"段の壁 "+k+" のふもと");
            }
            Assert.That(this.layout.CanyonTerrainDepth(0),Is.EqualTo(5000+clearance).Within(1e-9),"谷底");
        }

        /// <summary>地形の深さは中心へ向かって減らず連続で、傾きは縁の壁の下の斜面を超えない（粗いメッシュでも折り返さない）。</summary>
        [Test]
        public void TerrainDepthIsContinuousAndMonotonic(){
            double previous=0;
            double width=AsteriaLayout.CanyonRimWallThickness-AsteriaLayout.CanyonTerrainRimInset;
            double limit=(250+AsteriaLayout.CanyonTerrainClearance+AsteriaLayout.CanyonTerrainRimExtra)/width;
            for(double d=this.layout.CanyonTerrainHalfWidth+10;d>=0;d-=0.5){
                double depth=this.layout.CanyonTerrainDepth(d);
                Assert.That(depth,Is.GreaterThanOrEqualTo(previous-1e-9),"d = "+d);
                Assert.That(depth-previous,Is.LessThanOrEqualTo(0.5*limit+1e-6),"d = "+d);
                previous=depth;
            }
        }

        /// <summary>
        /// 地表 LOD の格子（間隔 25・50・100 m、位置はいろいろ）が地形の深さの点を直線でつないでも、縁の壁の外（縁の外 220 m より外）は凹まず、
        /// 最初の段から最後の段の踏み面（縁の外 20 m 〜 谷底の始まり）の下に収まる。斜面を壁の外側の面のちょうど下から始めた版は、壁の外のふもとが波打って凹んだ。
        /// </summary>
        [Test]
        public void TerrainInterpolationStaysUnderTheWallAndTreads([Values(25.0,50.0,100.0)]double cell){
            double half=this.layout.CanyonHalfWidth,run=this.layout.CanyonRun,clearance=AsteriaLayout.CanyonTerrainClearance;
            double wallOuter=-(AsteriaLayout.CanyonRimWallGap+AsteriaLayout.CanyonRimWallThickness),wallInner=-AsteriaLayout.CanyonRimWallGap;
            double floorStart=(this.layout.CanyonSteps-1)*run;
            for(int shift=0;shift<16;shift++){
                double offset=cell*shift/16;
                for(double x=wallOuter-300;x<floorStart;x+=cell/8){
                    // x を挟む格子の点 (v, v + cell) の深さを直線でつなぐ
                    double v=Math.Floor((x-offset)/cell)*cell+offset,t=(x-v)/cell;
                    double a=this.layout.CanyonTerrainDepth(half-v),b=this.layout.CanyonTerrainDepth(half-(v+cell));
                    double depth=a+(b-a)*t;
                    if(x<=wallOuter){Assert.That(depth,Is.LessThanOrEqualTo(1e-9),$"格子 {cell} m・ずらし {offset} m: 壁の外 {x} m が凹む");}
                    if(x>=wallInner){
                        // 踏み面の深さ（縁の外 20 m 〜 縁は最初の段）
                        double tread=x<=0?250:this.layout.CanyonTreadDepth(half-x);
                        Assert.That(depth,Is.GreaterThanOrEqualTo(tread+clearance-1e-6),$"格子 {cell} m・ずらし {offset} m: 縁から {x} m で段より上に出る");
                    }
                }
            }
        }

        /// <summary>経路の点は、始点・終点が寸法表の緯度・経度で、途中の点も中心線の上（距離 0）にあり、接線は経路に沿う。</summary>
        [Test]
        public void PathPointsLieOnTheCenterLine(){
            AsteriaLayout.ArcEnds[] arcs=this.layout.CanyonArcs;
            this.layout.CanyonPoint(0,out double x0,out double y0,out double z0,out _,out _,out _);
            Assert.That(Distance(x0,y0,z0,arcs[0].Ax,arcs[0].Ay,arcs[0].Az),Is.LessThan(0.01));
            double length=this.layout.CanyonLength;
            this.layout.CanyonPoint(length,out double x1,out double y1,out double z1,out _,out _,out _);
            AsteriaLayout.ArcEnds last=arcs[arcs.Length-1];
            Assert.That(Distance(x1,y1,z1,last.Bx,last.By,last.Bz),Is.LessThan(0.01));
            for(double along=0;along<=length;along+=length/37){
                this.layout.CanyonPoint(along,out double x,out double y,out double z,out double tx,out double ty,out double tz);
                // 弧の端では端点までの角を acos で測るので、許容は 0.5 m
                Assert.That(this.layout.CanyonDistance(x,y,z),Is.LessThan(0.5),"along = "+along);
                // 接線に沿って 100 m 進んだ点も中心線から離れない（接線の向きが違えば数十 m 以上離れる）
                double h=100/this.layout.Radius;
                Assert.That(this.layout.CanyonDistance(x+tx*h,y+ty*h,z+tz*h),Is.LessThan(0.5),"along = "+along);
            }
            // 経路の長さは数百 km（設計の目安 約 600 km）
            Assert.That(length,Is.InRange(400000,800000));
        }

        /// <summary>
        /// 峡谷の全長で、地形の高さは高さ源の上限（±MaximumAbsoluteHeightMeters）に収まり、峡谷の中は陸（海底より上）。
        /// 経路は 317〜410 km で岸に沿い、片側が海だった（回廊を陸にする前は −7,500 m まで掘っていた）。
        /// </summary>
        [Test]
        public void CanyonStaysOnLandWithinTheHeightBound(){
            AsteriaWorld world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            var height=new AsteriaHeightSource(world,this.layout);
            AsteriaCanyonModel model=this.Model();
            double limit=height.MaximumAbsoluteHeightMeters;
            for(double along=0;along<=model.Length;along+=1000){
                foreach(double across in new[]{-12000.0,-9990.0,-6000.0,0.0,6000.0,9990.0,12000.0}){
                    double h=model.Ground(along,across);
                    Assert.That(System.Math.Abs(h),Is.LessThanOrEqualTo(limit),$"along={along} across={across}");
                    if(System.Math.Abs(across)<this.layout.CanyonHalfWidth+this.layout.CanyonLandMargin){
                        // 陸の台地（基準 250 m、起伏 ±600 m 程度）から最大 5,000 m 掘る
                        Assert.That(h,Is.GreaterThan(AsteriaHeightSource.SeaFloor-5000+2500),$"along={along} across={across} は海底に掘られていない");
                    }
                }
            }
        }

        /// <summary>段の上の建物は、峡谷の中の踏み面にあり、足元は設計の段の高さ（格子の補間で 0.5 m 以内）、前面は次の段の壁の手前 20 m、奥は段の壁に掛からない。</summary>
        [Test]
        public void BuildingsStandOnFlatTreads([Values(5,60,180)]int segment){
            AsteriaCanyonModel model=this.Model();
            var buildings=model.Buildings(segment);
            Assert.That(buildings.Count,Is.GreaterThan(100),"両側 20 段に建物が並ぶ");
            double half=this.layout.CanyonHalfWidth,run=this.layout.CanyonRun;
            foreach(AsteriaCanyonModel.Building b in buildings){
                double front=half-System.Math.Abs(b.Across)+b.Depth/2;
                double back=front-b.Depth;
                Assert.That(front,Is.EqualTo((b.Tread+1)*run-AsteriaCanyonModel.BuildingMargin).Within(1e-6),"前面は段の中心の側の縁の手前");
                Assert.That(back,Is.GreaterThan(b.Tread*run),"奥は段の壁に掛からない");
                Assert.That(model.TreadHeight(b.Along,b.Across),Is.EqualTo(b.Base).Within(0.5),"足元は設計の段の高さ");
                // 足元の 4 隅の段の高さは、埋めた深さより浅く（隙間ができない）、地形はその下
                for(int i=0;i<4;i++){
                    double ca=b.Along+((i&1)==0?-0.5:0.5)*b.Length,cc=b.Across+((i&2)==0?-0.5:0.5)*b.Depth;
                    Assert.That(System.Math.Abs(model.TreadHeight(ca,cc)-b.Base),Is.LessThan(AsteriaCanyonModel.FootingDepth),"4 隅の段");
                    Assert.That(model.Ground(ca,cc),Is.LessThan(b.Base),"地形は段より下");
                }
                Assert.That(model.Uncarved(b.Along,b.Across)-b.Base,Is.EqualTo(250*(b.Tread+1)).Within(0.5),"段 "+b.Tread+" の深さ");
            }
        }

        /// <summary>段のメッシュは決定論的で、峡谷の幅と区間に収まり、頂点の高さは地形より上（段の壁のふもとの重なりを除く）。</summary>
        [Test]
        public void TerraceMeshIsDeterministicAndAboveTheTerrain(){
            AsteriaCanyonModel model=this.Model();
            UnityEngine.Mesh first=model.BuildTerraces(15,out AsteriaLocalFrame frame).Build("TerraceTestA",0);
            UnityEngine.Mesh second=model.BuildTerraces(15,out _).Build("TerraceTestB",0);
            try{
                Assert.That(second.vertexCount,Is.EqualTo(first.vertexCount));
                Assert.That(second.bounds,Is.EqualTo(first.bounds));
                Assert.That(first.vertexCount,Is.InRange(500,20000));
                UnityEngine.Bounds b=first.bounds;
                // 最初の段は縁の壁の内側の面（縁の外 RimWallGap）まで延びる
                Assert.That(System.Math.Max(-b.min.x,b.max.x),Is.LessThan(this.layout.CanyonHalfWidth+AsteriaCanyonModel.RimWallGap+1));
                Assert.That(System.Math.Max(-b.min.z,b.max.z),Is.LessThan(AsteriaCanyonModel.SegmentLength/2+1));
                // 踏み面の中ほどの高さは、地形より 1 m 以上上
                model.SegmentRange(15,out double from,out double to);
                for(int k=0;k+1<this.layout.CanyonSteps;k++){
                    double across=this.layout.CanyonHalfWidth-(k+0.5)*this.layout.CanyonRun;
                    double a=(from+to)/2;
                    Assert.That(model.TreadHeight(a,across)-model.Ground(a,across),Is.GreaterThanOrEqualTo(AsteriaLayout.CanyonTerrainClearance-1e-6),"段 "+k);
                }
            }finally{
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }

        /// <summary>区間の形は決定論的で、頂点は経路の区間と峡谷の幅（縁の壁まで）に収まり、数は上限より少ない。</summary>
        [Test]
        public void SegmentMeshIsDeterministicAndBounded(){
            AsteriaCanyonModel model=this.Model();
            UnityEngine.Mesh first=model.Build(15,out AsteriaLocalFrame frame).Build("CanyonTestA",0);
            UnityEngine.Mesh second=model.Build(15,out _).Build("CanyonTestB",0);
            try{
                Assert.That(second.vertexCount,Is.EqualTo(first.vertexCount));
                Assert.That(second.bounds,Is.EqualTo(first.bounds));
                Assert.That(first.vertexCount,Is.InRange(1000,60000));
                UnityEngine.Bounds b=first.bounds;
                double outer=this.layout.CanyonHalfWidth+AsteriaCanyonModel.RimWallGap+AsteriaCanyonModel.RimWallThickness;
                Assert.That(System.Math.Max(-b.min.x,b.max.x),Is.LessThan(outer+50));
                Assert.That(System.Math.Max(-b.min.z,b.max.z),Is.LessThan(AsteriaCanyonModel.SegmentLength/2+50));
                // 谷底（縁から約 5 km 下）から縁の壁の上（縁の上 300 m）まで
                Assert.That(b.min.y,Is.InRange(-5500f,-4000f));
                Assert.That(b.max.y,Is.InRange(0f,1500f));
                // 局所座標の原点は区間の中ほどの中心線の上（基準半径）
                model.SegmentRange(15,out double from,out double to);
                UnityEngine.Vector3 origin=model.Point(frame,(from+to)/2,0,0);
                Assert.That(origin.magnitude,Is.LessThan(0.01f));
            }finally{
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }

        /// <summary>導管は寸法表どおり（設計図の 30 km あたり 6 本 = 5 km ごと）、橋の両端は縁から 1 km 下の段に着く。</summary>
        [Test]
        public void ConduitsAndBridgesFollowTheTable(){
            AsteriaCanyonModel model=this.Model();
            var conduits=new System.Collections.Generic.List<double>();
            var bridges=new System.Collections.Generic.List<double>();
            for(int i=0;i<model.SegmentCount;i++){conduits.AddRange(model.Conduits(i));bridges.AddRange(model.Bridges(i));}
            // 5 km ごとの中ほど（2.5 km + 5 km × n）。経路の上の段は端の近くでも断面が経路に垂直なので、端から置く
            Assert.That(conduits[0],Is.EqualTo(2500).Within(1e-6));
            Assert.That(conduits[conduits.Count-1],Is.LessThanOrEqualTo(model.Length));
            for(int i=1;i<conduits.Count;i++){Assert.That(conduits[i]-conduits[i-1],Is.EqualTo(5000).Within(1e-6));}
            Assert.That(bridges.Count,Is.GreaterThan(0));
            Assert.That(model.BridgeHalfSpan,Is.EqualTo(this.layout.CanyonHalfWidth-4*this.layout.CanyonRun).Within(1e-9));
            foreach(double a in bridges){
                model.BridgeLandings(a,out double minus,out double plus);
                foreach((int side,double landing) in new[]{(-1,minus),(1,plus)}){
                    // 橋の端は段の上（段の壁の手前）に着き、その段は掘る前の地面から 1 km 下
                    double end=model.BridgeHalfSpan+AsteriaCanyonModel.BuildingMargin;
                    Assert.That(model.TreadHeight(a,side*(end+30)),Is.EqualTo(landing).Within(AsteriaCanyonModel.FootingDepth/2),"橋の端の段は平ら");
                    Assert.That(model.Uncarved(a,side*end)-landing,Is.EqualTo(model.BridgeDepthBelowRim).Within(1e-6),"橋の端の段");
                }
            }
        }

        /// <summary>
        /// 経路の端の丸みの座標は、峡谷の距離（端点までの距離）と一致し、横（φ = ±π/2）で経路の上の点とつながる。
        /// 丸みの建物は段の上（足元は設計の段の高さ、4 隅の地形はその下）にあり、端の区間の段のメッシュは丸みまで延びて地形より上にある。
        /// </summary>
        [Test]
        public void CapsContinueTheTerracesAroundTheEnds([Values(0,1)]int end){
            AsteriaCanyonModel model=this.Model();
            double half=this.layout.CanyonHalfWidth,run=this.layout.CanyonRun,along=end==0?0:model.Length;
            foreach(double r in new[]{half-run*0.5,half*0.6,half+AsteriaCanyonModel.RimWallGap}){
                for(int i=1;i<12;i++){
                    double phi=-Math.PI/2+Math.PI*i/12;
                    model.CapDirection(end,r,phi,out double x,out double y,out double z);
                    AsteriaFrames.BodyToLayout(x,y,z,out double lx,out double ly,out double lz);
                    Assert.That(this.layout.CanyonDistance(lx,ly,lz),Is.EqualTo(r).Within(0.5),$"r={r} φ={phi}");
                }
                foreach(int side in new[]{-1,1}){
                    model.CapDirection(end,r,side*Math.PI/2,out double x,out double y,out double z);
                    model.Direction(along,side*r,out double sx,out double sy,out double sz);
                    Assert.That(this.Distance(x,y,z,sx,sy,sz),Is.LessThan(0.01),$"横の端 r={r} side={side}");
                }
            }
            var buildings=model.CapBuildings(end);
            Assert.That(buildings.Count,Is.GreaterThan(300),"丸みの段に建物が並ぶ");
            foreach(AsteriaCanyonModel.Building b in buildings){
                // Along は向き φ、Across は端の中心からの距離 r
                double fromRim=half-b.Across;
                Assert.That(fromRim+b.Depth/2,Is.EqualTo((b.Tread+1)*run-AsteriaCanyonModel.BuildingMargin).Within(1e-6),"前面は段の中心の側の縁の手前");
                Assert.That(fromRim-b.Depth/2,Is.GreaterThan(b.Tread*run),"奥は段の壁に掛からない");
                Assert.That(b.Along,Is.InRange(-Math.PI/2,Math.PI/2),"丸みの中");
                double tread=model.CapUncarved(end,b.Across,b.Along)-250*(b.Tread+1);
                Assert.That(tread,Is.EqualTo(b.Base).Within(0.5),"足元は設計の段の高さ");
                for(int i=0;i<4;i++){
                    double p=b.Along+((i&1)==0?-0.5:0.5)*b.Length/b.Across,r=b.Across+((i&2)==0?-0.5:0.5)*b.Depth;
                    Assert.That(model.CapGround(end,r,p),Is.LessThan(b.Base),"地形は段より下");
                }
            }
            int segment=end==0?0:model.SegmentCount-1;
            UnityEngine.Mesh first=model.BuildTerraces(segment,out _).Build("CapTestA",0);
            UnityEngine.Mesh second=model.BuildTerraces(segment,out _).Build("CapTestB",0);
            try{
                Assert.That(second.vertexCount,Is.EqualTo(first.vertexCount));
                Assert.That(second.bounds,Is.EqualTo(first.bounds));
                // 区間の長さ方向に、端の丸み（縁の壁の内側の面まで）だけ延びる
                model.SegmentRange(segment,out double from,out double to);
                double reach=(to-from)/2+half+AsteriaCanyonModel.RimWallGap;
                UnityEngine.Bounds bounds=first.bounds;
                double extent=end==0?-bounds.min.z:bounds.max.z;
                Assert.That(extent,Is.InRange(reach-10,reach+1));
            }finally{
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
            // 丸みの踏み面の中ほどは、地形より 1 m 以上上
            for(int k=0;k+1<this.layout.CanyonSteps;k++){
                double r=half-(k+0.5)*run;
                foreach(double phi in new[]{-1.2,0.0,0.7}){
                    double tread=model.CapUncarved(end,r,phi)-250*(k+1);
                    Assert.That(tread-model.CapGround(end,r,phi),Is.GreaterThanOrEqualTo(AsteriaLayout.CanyonTerrainClearance-1e-6),$"段 {k} φ={phi}");
                }
            }
        }

        private AsteriaCanyonModel Model(){
            AsteriaWorld world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            return new AsteriaCanyonModel(world,this.layout,new AsteriaHeightSource(world,this.layout));
        }

        /// <summary>2 つの単位方向の間の弦の長さ（m）。acos は近い点で精度が落ちる（1 − 1e-16 で約 0.1 m）ので弦で測ります。</summary>
        private double Distance(double ax,double ay,double az,double bx,double by,double bz){
            double dx=ax-bx,dy=ay-by,dz=az-bz;
            return Math.Sqrt(dx*dx+dy*dy+dz*dz)*this.layout.Radius;
        }
    }
}
