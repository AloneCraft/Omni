using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 都市の生成の C# 版（Runtime/City）が、基準実装（仕様/Asteria/city/）と同じ都市を作ることを確かめます。
    /// 参照値は Fixtures/AsteriaCityReference.json（仕様/Asteria/city/make_city_fixture.py が生成。窓は名所の塔を中心にした 8 km 四方）。
    /// 番号・種類・型は完全一致、位置・長さ・高さは 1e-6 m 以内。
    /// </summary>
    public sealed class AsteriaCityPlanTests{
        private const string FixturePath="Assets/Omni/Development/Tests/EditMode/Asteria/Fixtures/AsteriaCityReference.json";
        private Dictionary<string,object> fixture;
        private AsteriaCityEnvironment env;
        private AsteriaCitySkeleton skeleton;
        private AsteriaCityCorridors corridors;
        private AsteriaCityDistricts districts;
        private AsteriaCityBlocks blocks;
        private double trunkWidth;
        private AsteriaLayout layout;
        // 窓の詳しいラスタと粗い計画（段 2）は作るのに時間がかかるので、使う試験で 1 回だけ作って共有する。
        // 窓は実際の都市と同じ実証都市の窓（寸法表 city.plan.demo。26 km 四方）。固定の試験の窓（8 km）は、窓の端から 4 km（DET-2）を除くと内側が残らず、窓の統計を作れない。
        // 支線の駅は窓ごとに骨格へ足され、前の窓の分は消えるので、固定の試験の窓の骨格を壊さないよう、骨格から別に作る。
        private AsteriaCitySkeleton regionSkeleton;
        private AsteriaCityRaster regionFine;
        private AsteriaCityRegion regionBuilt;

        [OneTimeSetUp]
        public void Generate(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.fixture=(Dictionary<string,object>)AsteriaJson.Parse(File.ReadAllText(FixturePath));
            this.env=new AsteriaCityEnvironment(world);
            this.skeleton=new AsteriaCitySkeleton(this.env);
            this.corridors=new AsteriaCityCorridors(this.env,this.skeleton);
            var window=(Dictionary<string,object>)this.fixture["window"];
            var center=(List<object>)window["center"];
            this.districts=new AsteriaCityDistricts(this.env,this.skeleton,this.corridors,new CityPoint((double)center[0],(double)center[1]),(double)window["size"]);
            this.blocks=new AsteriaCityBlocks(this.env,this.skeleton,this.districts);
            this.trunkWidth=world.Node("landmarks","maglev").Number("trackWidth");
            this.layout=new AsteriaLayout(world);
        }

        private AsteriaCityRegion BuiltRegion(){
            if(this.regionBuilt==null){
                AsteriaNode demo=this.env.World.Node("city","plan","demo");
                double[] center=demo.Numbers("center");
                double size=demo.Number("size")+2*demo.Number("margin");
                this.regionSkeleton=new AsteriaCitySkeleton(this.env);
                var regionCorridors=new AsteriaCityCorridors(this.env,this.regionSkeleton);
                var regionDistricts=new AsteriaCityDistricts(this.env,this.regionSkeleton,regionCorridors,new CityPoint(center[0],center[1]),size);
                var regionBlocks=new AsteriaCityBlocks(this.env,this.regionSkeleton,regionDistricts);
                this.regionFine=new AsteriaCityRaster(this.env,this.regionSkeleton,regionCorridors,regionBlocks,regionDistricts.Grid,this.trunkWidth);
                var region=new AsteriaCityRegion(this.env,this.regionSkeleton,this.layout,this.regionFine,this.trunkWidth);
                region.Build();
                this.regionBuilt=region;
            }
            return this.regionBuilt;
        }

        private Dictionary<string,object> Section(string key)=>(Dictionary<string,object>)this.fixture[key];
        private static List<object> Rows(Dictionary<string,object> d,string key)=>(List<object>)d[key];
        private List<object> Rows(string key)=>(List<object>)this.fixture[key];
        private static double D(object o)=>(double)o;
        private static long L(object o)=>(long)Math.Round((double)o);

        /// <summary>食い違いを集め、最初の数件を添えて失敗させる。</summary>
        private sealed class Diff{
            private readonly List<string> messages=new List<string>();
            public int Count{get;private set;}
            public void Check(bool ok,string message){
                if(ok){return;}
                this.Count++;
                if(this.messages.Count<12){this.messages.Add(message);}
            }
            public void Near(double actual,double expected,double tolerance,string what){
                this.Check(Math.Abs(actual-expected)<=tolerance||(double.IsInfinity(actual)&&actual==expected),$"{what}: {actual:R} != {expected:R}");
            }
            public void AssertNone(string section){
                Assert.That(this.Count,Is.Zero,section+" の食い違い "+this.Count+" 件:\n"+string.Join("\n",this.messages));
            }
        }

        [Test]
        public void SkeletonMatchesTheReference(){
            var sk=this.Section("skeleton");
            var diff=new Diff();
            diff.Near(this.skeleton.AvenueBearing,D(sk["avenueBearing"]),1e-9,"大通りの方位");
            var bearings=Rows(sk,"radialBearings");
            diff.Check(bearings.Count==this.skeleton.RadialBearings.Count,$"放射の数 {this.skeleton.RadialBearings.Count} != {bearings.Count}");
            for(int i=0;i<Math.Min(bearings.Count,this.skeleton.RadialBearings.Count);i++){diff.Near(this.skeleton.RadialBearings[i],D(bearings[i]),1e-9,$"放射 {i}");}
            var lines=Rows(sk,"lines");
            diff.Check(lines.Count==this.skeleton.Lines.Count,$"線の数 {this.skeleton.Lines.Count} != {lines.Count}");
            for(int i=0;i<Math.Min(lines.Count,this.skeleton.Lines.Count);i++){
                var r=(Dictionary<string,object>)lines[i];
                CityLine l=this.skeleton.Lines[i];
                diff.Check(l.Kind==(string)r["kind"]&&l.Name==(string)r["name"]&&l.Pts.Count==L(r["count"]),$"線 {i}: {l.Kind} {l.Name} {l.Pts.Count} != {r["kind"]} {r["name"]} {r["count"]}");
            }
            var nodes=Rows(sk,"nodes");
            diff.Check(nodes.Count==this.skeleton.Nodes.Count,$"節点の数 {this.skeleton.Nodes.Count} != {nodes.Count}");
            for(int i=0;i<Math.Min(nodes.Count,this.skeleton.Nodes.Count);i++){
                var r=(List<object>)nodes[i];
                diff.Near(this.skeleton.Nodes[i].X,D(r[0]),1e-6,$"節点 {i} x");
                diff.Near(this.skeleton.Nodes[i].Y,D(r[1]),1e-6,$"節点 {i} y");
            }
            var edges=Rows(sk,"edges");
            diff.Check(edges.Count==this.skeleton.Edges.Count,$"辺の数 {this.skeleton.Edges.Count} != {edges.Count}");
            for(int i=0;i<Math.Min(edges.Count,this.skeleton.Edges.Count);i++){
                var r=(List<object>)edges[i];
                CityEdge e=this.skeleton.Edges[i];
                diff.Check(e.A==L(r[0])&&e.B==L(r[1])&&e.Line==L(r[2]),$"辺 {i}: {e.A}-{e.B} 線 {e.Line} != {r[0]}-{r[1]} 線 {r[2]}");
                diff.Near(e.Length,D(r[3]),1e-6,$"辺 {i} の長さ");
            }
            diff.Check(this.skeleton.GateNode==L(sk["gateNode"]),$"峡谷の門の節点 {this.skeleton.GateNode} != {sk["gateNode"]}");
            var stations=Rows(sk,"trunkStations");
            diff.Check(stations.Count==this.skeleton.TrunkStationCount,$"幹線の駅の数 {this.skeleton.TrunkStationCount} != {stations.Count}");
            for(int i=0;i<Math.Min(stations.Count,this.skeleton.TrunkStationCount);i++){
                var r=(List<object>)stations[i];
                CityStation s=this.skeleton.Stations[i];
                diff.Check(s.Id==L(r[0])&&s.Node==L(r[3])&&s.Edge==L(r[4])&&(s.Interchange?1:0)==L(r[5])&&(s.Express?1:0)==L(r[6]),$"駅 {i} の属性");
                diff.Near(s.X,D(r[1]),1e-6,$"駅 {i} x");
                diff.Near(s.Y,D(r[2]),1e-6,$"駅 {i} y");
                diff.Near(s.Arc,D(r[7]),1e-6,$"駅 {i} の弧長");
            }
            diff.AssertNone("骨格");
        }

        [Test]
        public void CorridorsMatchTheReference(){
            var items=this.Rows("corridors");
            var diff=new Diff();
            diff.Check(items.Count==this.corridors.Items.Count,$"回廊の数 {this.corridors.Items.Count} != {items.Count}");
            for(int i=0;i<Math.Min(items.Count,this.corridors.Items.Count);i++){
                var r=(List<object>)items[i];
                CityCorridor c=this.corridors.Items[i];
                diff.Check(c.Kind==(string)r[0]&&c.Pts.Count==L(r[3]),$"回廊 {i}: {c.Kind} {c.Pts.Count} != {r[0]} {r[3]}");
                diff.Near(c.Width,D(r[1]),1e-9,$"回廊 {i} の幅");
                diff.Near(c.Canal,D(r[2]),1e-9,$"回廊 {i} の運河");
                diff.Near(AsteriaCityMath.PolylineLength(c.Pts),D(r[4]),1e-6,$"回廊 {i} の長さ");
            }
            diff.AssertNone("回廊");
        }

        [Test]
        public void OwnerRasterMatchesTheReference(){
            var owner=this.Rows("owner");
            var diff=new Diff();
            diff.Check(owner.Count==this.districts.Owner.Length,$"升の数 {this.districts.Owner.Length} != {owner.Count}");
            // 駅の座標の末尾の桁の差（許容 1e-6 では見えない差が、最短路の同着の升の持ち主を入れ替えうる）
            double maxTrunk=0,maxSecondary=0;
            var stations=Rows(this.Section("skeleton"),"trunkStations");
            for(int i=0;i<Math.Min(stations.Count,this.skeleton.TrunkStationCount);i++){
                var r=(List<object>)stations[i];
                maxTrunk=Math.Max(maxTrunk,Math.Max(Math.Abs(this.skeleton.Stations[i].X-D(r[1])),Math.Abs(this.skeleton.Stations[i].Y-D(r[2]))));
            }
            var secondary=Rows(this.Section("skeleton"),"secondaryStations");
            for(int i=0;i<Math.Min(secondary.Count,this.skeleton.Stations.Count-this.skeleton.TrunkStationCount);i++){
                var r=(List<object>)secondary[i];
                CityStation s=this.skeleton.Stations[this.skeleton.TrunkStationCount+i];
                maxSecondary=Math.Max(maxSecondary,Math.Max(Math.Abs(s.X-D(r[1])),Math.Abs(s.Y-D(r[2]))));
            }
            for(int c=0;c<Math.Min(owner.Count,this.districts.Owner.Length);c++){
                long expected=L(owner[c]);
                int i=c%this.districts.Grid.Nx,j=c/this.districts.Grid.Nx;
                diff.Check(this.districts.Owner[c]==expected,$"升 ({i},{j}): {this.districts.Owner[c]} != {expected}（距離 {this.districts.Dist[c]:R}、歩ける {this.districts.Walk[c]}、建てられる {this.districts.Buildable[c]}）");
            }
            // 三角関数の最後の桁の差（Python と C# の実装の違い。2026-10-04 は幹線で 1.9e-10 m）は許すが、1e-6 m を超えたら別の原因
            diff.Check(maxTrunk<=1e-6&&maxSecondary<=1e-6,$"駅の座標の最大の差: 幹線 {maxTrunk:R} m、支線 {maxSecondary:R} m");
            diff.AssertNone("持ち主の格子");
            TestContext.WriteLine($"駅の座標の最大の差: 幹線 {maxTrunk:R} m、支線 {maxSecondary:R} m");
        }

        [Test]
        public void HoodsMatchTheReference(){
            var diff=new Diff();
            var grid=this.Section("grid");
            diff.Near(this.districts.Grid.X0,D(grid["x0"]),1e-6,"格子の x0");
            diff.Near(this.districts.Grid.Y0,D(grid["y0"]),1e-6,"格子の y0");
            diff.Check(this.districts.Grid.Nx==L(grid["nx"])&&this.districts.Grid.Ny==L(grid["ny"]),"格子の大きさ");
            var counts=this.Section("rasterCounts");
            int Count(bool[] a){int n=0;foreach(bool b in a){if(b){n++;}}return n;}
            int corridorCells=0;
            foreach(int c in this.districts.Corridor){if(c>=0){corridorCells++;}}
            diff.Check(Count(this.districts.Walk)==L(counts["walk"]),$"歩ける升 {Count(this.districts.Walk)} != {counts["walk"]}");
            diff.Check(Count(this.districts.Buildable)==L(counts["buildable"]),$"建てられる升 {Count(this.districts.Buildable)} != {counts["buildable"]}");
            diff.Check(corridorCells==L(counts["corridor"]),$"回廊の升 {corridorCells} != {counts["corridor"]}");
            diff.Check(Count(this.districts.Canal)==L(counts["canal"]),$"運河の升 {Count(this.districts.Canal)} != {counts["canal"]}");
            diff.Check(Count(this.districts.Transit)==L(counts["transit"]),$"高架の帯の升 {Count(this.districts.Transit)} != {counts["transit"]}");
            var secondary=Rows(this.Section("skeleton"),"secondaryStations");
            int secondaryCount=this.skeleton.Stations.Count-this.skeleton.TrunkStationCount;
            diff.Check(secondary.Count==secondaryCount,$"支線の駅の数 {secondaryCount} != {secondary.Count}");
            for(int i=0;i<Math.Min(secondary.Count,secondaryCount);i++){
                var r=(List<object>)secondary[i];
                CityStation s=this.skeleton.Stations[this.skeleton.TrunkStationCount+i];
                diff.Check(s.Id==L(r[0])&&(s.Interchange?1:0)==L(r[3]),$"支線の駅 {i}: {s.Id} != {r[0]}");
                diff.Near(s.X,D(r[1]),1e-6,$"支線の駅 {i} x");
                diff.Near(s.Y,D(r[2]),1e-6,$"支線の駅 {i} y");
            }
            var hoods=this.Rows("hoods");
            diff.Check(hoods.Count==this.districts.Hoods.Count,$"近隣の数 {this.districts.Hoods.Count} != {hoods.Count}");
            for(int i=0;i<Math.Min(hoods.Count,this.districts.Hoods.Count);i++){
                var r=(List<object>)hoods[i];
                CityHood h=this.districts.Hoods[i];
                diff.Check(h.Id==L(r[0])&&h.District==L(r[1])&&h.Role==(string)r[2]&&h.Era==L(r[3])&&(h.Active?1:0)==L(r[4])&&h.Cells==L(r[7]),
                           $"近隣 {i}: {h.Id} 地区 {h.District} {h.Role} 世代 {h.Era} 升 {h.Cells} != {r[0]} 地区 {r[1]} {r[2]} 世代 {r[3]} 升 {r[7]}");
                diff.Near(h.CentroidX,D(r[5]),1e-6,$"近隣 {i} の重心 x");
                diff.Near(h.CentroidY,D(r[6]),1e-6,$"近隣 {i} の重心 y");
                diff.Near(h.Orientation,D(r[8]),1e-9,$"近隣 {i} の向き");
            }
            diff.AssertNone("近隣");
        }

        [Test]
        public void BlocksAndBuildingsMatchTheReference(){
            var diff=new Diff();
            var blocks=this.Rows("blocks");
            diff.Check(blocks.Count==this.blocks.Blocks.Count,$"街区の数 {this.blocks.Blocks.Count} != {blocks.Count}");
            for(int i=0;i<Math.Min(blocks.Count,this.blocks.Blocks.Count);i++){
                var r=(List<object>)blocks[i];
                CityBlock b=this.blocks.Blocks[i];
                string facility=b.Facility??"";
                diff.Check(b.Key==(uint)L(r[0])&&b.Hood==L(r[1])&&b.Kind==(string)r[2]&&facility==(string)r[6],
                           $"街区 {i}: {b.Key} {b.Hood} {b.Kind} {facility} != {r[0]} {r[1]} {r[2]} {r[6]}");
                diff.Near(b.CenterX,D(r[3]),1e-6,$"街区 {i} x");
                diff.Near(b.CenterY,D(r[4]),1e-6,$"街区 {i} y");
                diff.Near(b.Size,D(r[5]),1e-6,$"街区 {i} の大きさ");
            }
            var buildings=this.Rows("buildings");
            diff.Check(buildings.Count==this.blocks.Buildings.Count,$"建物の数 {this.blocks.Buildings.Count} != {buildings.Count}");
            for(int i=0;i<Math.Min(buildings.Count,this.blocks.Buildings.Count);i++){
                var r=(List<object>)buildings[i];
                CityBuilding bd=this.blocks.Buildings[i];
                diff.Check(bd.Key==(uint)L(r[0])&&bd.Type==(string)r[1],$"建物 {i}: {bd.Key} {bd.Type} != {r[0]} {r[1]}");
                diff.Near(bd.X,D(r[2]),1e-6,$"建物 {i} x");
                diff.Near(bd.Y,D(r[3]),1e-6,$"建物 {i} y");
                diff.Near(bd.W,D(r[4]),1e-6,$"建物 {i} の幅");
                diff.Near(bd.D,D(r[5]),1e-6,$"建物 {i} の奥行き");
                diff.Near(bd.H,D(r[6]),1e-6,$"建物 {i} の高さ");
            }
            diff.AssertNone("街区と建物");
        }

        /// <summary>
        /// 遠景のラスタ（SCALE-1）が近景のメッシュと同じ計画を表すこと: どの建物の箱も屋根の画素に現れ、
        /// 平均の高さから求めた体積の合計が箱の体積の合計と 2% 以内で合い、灯りは建物の体積を超えず、屋根・緑・水の合計は 1 以下（近景と同じ重なりの順）。
        /// 夜の灯りの層: 幹線の軌道の上には線の灯りがあり、色温度の寄せは 0〜1。
        /// </summary>
        [Test]
        public void FarRasterKeepsTheFootprintsAndVolume(){
            var raster=new AsteriaCityRaster(this.env,this.skeleton,this.corridors,this.blocks,this.districts.Grid,this.trunkWidth);
            CityGrid g=raster.Grid;
            var diff=new Diff();
            var boxes=new List<CityBox>();
            double expected=0;
            foreach(CityBuilding bd in this.blocks.Buildings){
                boxes.Clear();
                AsteriaCityGrammar.Parts(bd,boxes);
                foreach(CityBox box in boxes){
                    expected+=box.W*box.D*(box.Z1-Math.Max(box.Z0,0));
                    // 箱の中心から 5 m 以内に標本点があるので、中心の画素か隣の画素に屋根と高さが出る
                    diff.Check(g.TryIndex(box.X,box.Y,out int i,out int j),$"建物 {bd.Id} の箱が窓の外");
                    double roof=0,height=0;
                    for(int a=Math.Max(0,i-1);a<=Math.Min(g.Nx-1,i+1);a++){
                        for(int b=Math.Max(0,j-1);b<=Math.Min(g.Ny-1,j+1);b++){
                            roof=Math.Max(roof,raster.Value(a,b,0));
                            height=Math.Max(height,raster.Value(a,b,3));
                        }
                    }
                    diff.Check(roof>0&&height>0,$"建物 {bd.Id}（{bd.Type}）の箱 ({box.X:0.0}, {box.Y:0.0}) が屋根 {roof} 高さ {height}");
                }
            }
            double volume=0;
            int saturated=0;
            for(int j=0;j<g.Ny;j++){
                for(int i=0;i<g.Nx;i++){
                    double a=raster.Value(i,j,3);
                    if(a>=1){saturated++;}
                    volume+=a*AsteriaCityRaster.HeightScale*g.Cell*g.Cell;
                    diff.Check(raster.Value(i,j,4)<=a+1.5/255,$"画素 ({i}, {j}) の灯り {raster.Value(i,j,4)} が高さ {a} を超える");
                    double warmth=raster.Value(i,j,6);
                    diff.Check(warmth>=0&&warmth<=1,$"画素 ({i}, {j}) の色温度の寄せ {warmth}");
                    double cover=raster.Value(i,j,0)+raster.Value(i,j,1)+raster.Value(i,j,2);
                    diff.Check(cover<=1+2.0/255,$"画素 ({i}, {j}) の屋根・緑・水の合計 {cover} が 1 を超える");
                }
            }
            diff.Check(Math.Abs(volume/expected-1)<0.02,$"体積 {volume:0} m³ が箱の合計 {expected:0} m³ と食い違う（上限で切れた画素 {saturated}）");
            // 夜の灯り: 幹線の軌道の上の画素には線の灯り（G）があり、窓の灯りの色温度の寄せ（B）は 0〜1
            int trunkTexels=0,trunkLit=0;
            foreach(CityEdge edge in this.skeleton.Edges){
                foreach(CityPoint q in AsteriaCityMath.Resample(edge.Pts,250.0)){
                    if(!g.TryIndex(q.X,q.Y,out int i,out int j)){continue;}
                    trunkTexels++;
                    if(raster.Value(i,j,5)>0){trunkLit++;}
                }
            }
            diff.Check(trunkTexels>0&&trunkLit==trunkTexels,$"幹線の上の画素 {trunkTexels} のうち線の灯りがあるのは {trunkLit}");
            diff.AssertNone("遠景のラスタ");
        }

        /// <summary>
        /// 窓の外の粗い計画（段 2、AsteriaCityRegion）が窓の中の詳しいラスタと同じ平均を表すこと（SCALE-1）。
        /// 比べるのは窓の端から CalibrationReach（4 km。DET-2）より内側の升だけ（端の帯は窓の外が欠けた不完全な値で、窓の統計にも使わない）:
        /// 建物の体積の合計・屋根と広場の割合の合計が 5% 以内、緑の割合の合計が 10% 以内、灯りの点いた体積の合計が 25% 以内、
        /// 灯りの有無（最寄りの幹線の駅の地区の稼働）が詳しいラスタと 6 割以上一致、幹線の軌道のある升には線の灯りがあり、歩けない所と中央都市区の外は空。
        /// （端の帯を窓の統計に含めていたときは、内側の体積が 14% 低く、緑が 24% 高かった。）
        /// </summary>
        [Test]
        public void RegionPlanAgreesWithTheFineRasterInsideTheWindow(){
            AsteriaCityRegion region=this.BuiltRegion();
            AsteriaCityRaster fine=this.regionFine;
            Assert.That(region.Done);
            CityGrid rg=region.Grid,fg=fine.Grid;
            var diff=new Diff();
            double fineVolume=0,coarseVolume=0,fineRoof=0,coarseRoof=0,fineGreen=0,coarseGreen=0,fineLitTotal=0,coarseLitTotal=0;
            int cells=0,agree=0,lineCells=0,lineLit=0;
            int ratio=(int)Math.Round(rg.Cell/fg.Cell);
            double reach=AsteriaCityRegion.CalibrationReach(fg);
            for(int j=0;j<rg.Ny;j++){
                for(int i=0;i<rg.Nx;i++){
                    rg.Center(i,j,out double x,out double y);
                    int k=j*rg.Nx+i;
                    bool walk=this.env.Walkable(x,y)&&this.env.SpireDistance(x,y)<=this.env.RegionRadius+rg.Cell/2;
                    if(!walk){diff.Check(region.Plan[4*k]==0&&region.Plan[4*k+3]==0&&region.Lights[4*k]==0,$"歩けない升 ({i}, {j}) に値がある");}
                    // 升が、窓の端から reach だけ内側の範囲に収まっているか
                    double x0=x-rg.Cell/2,y0=y-rg.Cell/2;
                    if(x0<fg.X0+reach||y0<fg.Y0+reach||x0+rg.Cell>fg.X1-reach||y0+rg.Cell>fg.Y1-reach||!walk){continue;}
                    int fi0=(int)Math.Round((x0-fg.X0)/fg.Cell),fj0=(int)Math.Round((y0-fg.Y0)/fg.Cell);
                    double volume=0,roof=0,green=0,lit=0;
                    for(int b=0;b<ratio;b++){
                        for(int a=0;a<ratio;a++){
                            volume+=fine.Value(fi0+a,fj0+b,3);roof+=fine.Value(fi0+a,fj0+b,0);green+=fine.Value(fi0+a,fj0+b,1);lit+=fine.Value(fi0+a,fj0+b,4);
                        }
                    }
                    volume/=ratio*ratio;roof/=ratio*ratio;green/=ratio*ratio;lit/=ratio*ratio;
                    fineVolume+=volume;coarseVolume+=region.Plan[4*k+3]/255.0;
                    fineRoof+=roof;coarseRoof+=region.Plan[4*k]/255.0;
                    fineGreen+=green;coarseGreen+=region.Plan[4*k+1]/255.0;
                    fineLitTotal+=lit;coarseLitTotal+=region.Lights[4*k]/255.0;
                    cells++;
                    bool fineLit=lit>0.5*volume&&volume>0.02;
                    bool coarseLit=region.Lights[4*k]>0;
                    if(volume>0.02){if(fineLit==coarseLit){agree++;}}
                    if(region.Lights[4*k+1]>0){lineCells++;if(region.Lights[4*k+1]>=1){lineLit++;}}
                }
            }
            Assert.That(cells,Is.GreaterThan(100),"窓の中の升");
            diff.Check(Math.Abs(coarseVolume/fineVolume-1)<0.05,$"体積の合計 粗い {coarseVolume:0.0} 詳しい {fineVolume:0.0}");
            diff.Check(Math.Abs(coarseRoof/fineRoof-1)<0.05,$"屋根と広場の合計 粗い {coarseRoof:0.0} 詳しい {fineRoof:0.0}");
            diff.Check(Math.Abs(coarseGreen/fineGreen-1)<0.10,$"緑の合計 粗い {coarseGreen:0.0} 詳しい {fineGreen:0.0}");
            // 灯りの点いた体積の合計（遠景で見えるのは合計）。升ごとの有無は、最寄りの駅の領域と歩行距離で決まる実際の地区が境でずれるので 6 割以上
            diff.Check(Math.Abs(coarseLitTotal-fineLitTotal)<=0.25*Math.Max(coarseLitTotal,fineLitTotal)+1e-9,$"灯りの点いた体積の合計 粗い {coarseLitTotal:0.0} 詳しい {fineLitTotal:0.0}");
            diff.Check(agree>=0.6*cells,$"灯りの有無の一致 {agree}/{cells}");
            diff.Check(lineCells>0,"幹線の線の灯りの升がない");
            diff.AssertNone("粗い計画");
            TestContext.WriteLine($"窓の内側（端から {reach:0} m 以上）の升 {cells}: 体積の比 {coarseVolume/fineVolume:0.0000} 屋根 {coarseRoof/fineRoof:0.0000} 緑 {coarseGreen/fineGreen:0.0000}");
        }

        /// <summary>
        /// 容積率の表（窓の統計）が、窓の端から CalibrationReach の中（窓の外が欠けた不完全な値。DET-2）を標本にしていないこと。
        /// 標本の多い 3 つの区間で、表の平均の高さと屋根が、詳しいラスタの窓の端から 4 km 以上の標本から独立に求めた平均と合う
        /// （端の帯を含めると、同じ容積率の区間でも平均の高さが 1 割〜半分低く、窓の外全体の高さの基準が低い容積率の側で段になった）。
        /// 最寄りの幹線の駅は、表の作り方（駅の索引）と別に、全部の駅との距離から求める。
        /// </summary>
        [Test]
        public void RegionTableIgnoresTheWindowFringe(){
            AsteriaCityRegion region=this.BuiltRegion();
            CityGrid g=this.regionFine.Grid;
            double reach=AsteriaCityRegion.CalibrationReach(g);
            Assert.That(reach,Is.EqualTo(AsteriaCityRegion.LocalityRange),"実際の窓は、端から 4 km を除いても内側が残る");
            Assert.That(AsteriaCityRegion.CalibrationReach(new CityGrid(0,0,20,400,400)),Is.EqualTo(2000.0),"小さな窓（8 km 四方）は、窓の幅の 1/4 まで縮めて内側を残す");
            var trunk=new List<CityStation>();
            foreach(CityStation s in this.regionSkeleton.Stations){if(!s.Secondary){trunk.Add(s);}}
            int bins=AsteriaCityRegion.Bins;
            var count=new int[bins];
            var height=new double[bins];
            var roof=new double[bins];
            int step=Math.Max(1,(int)Math.Round(100.0/g.Cell));
            for(int j=step/2;j<g.Ny;j+=step){
                for(int i=step/2;i<g.Nx;i+=step){
                    g.Center(i,j,out double x,out double y);
                    if(!this.env.Walkable(x,y)||x<g.X0+reach||x>g.X1-reach||y<g.Y0+reach||y>g.Y1-reach){continue;}
                    double nearest=double.PositiveInfinity;
                    foreach(CityStation s in trunk){nearest=Math.Min(nearest,AsteriaCityMath.Hyp(x-s.X,y-s.Y));}
                    int bin=AsteriaCityRegion.BinOf(region.FarBase(x,y,nearest));
                    count[bin]++;
                    height[bin]+=this.regionFine.Value(i,j,3);
                    roof[bin]+=this.regionFine.Value(i,j,0);
                }
            }
            var order=new List<int>();
            for(int b=0;b<bins;b++){order.Add(b);}
            order.Sort((a,b)=>count[b].CompareTo(count[a]));
            for(int rank=0;rank<3;rank++){
                int b=order[rank];
                Assert.That(count[b],Is.GreaterThan(1000),$"区間 {b} の標本");
                double far=Math.Exp(Math.Log(AsteriaCityRegion.FarMin)+(b+0.5)/bins*(Math.Log(AsteriaCityRegion.FarMax)-Math.Log(AsteriaCityRegion.FarMin)));
                region.Lookup(far,out double tableRoof,out _,out _,out double tableHeight,out _);
                Assert.That(tableHeight,Is.EqualTo(height[b]/count[b]).Within(0.03*height[b]/count[b]),$"区間 {b}（容積率 {far:0.0}、標本 {count[b]}）の平均の高さ");
                Assert.That(tableRoof,Is.EqualTo(roof[b]/count[b]).Within(0.03*roof[b]/count[b]),$"区間 {b} の屋根");
            }
        }

        /// <summary>
        /// 窓の外の粗い計画の容積率の表（窓の統計）が、窓に標本が 1〜2 個しかない区間（駅前の広場や名所の塔の足元）の偶然の値で窓の外の全域を塗らないこと。
        /// 窓の範囲より低い容積率（外縁）と高い容積率（中心）では、端の信頼できる区間の値を使い、平均の高さだけ容積率に比例して増える
        /// （以前は端の区間 1 つをそのまま写し、中心の近くが緑 100%・屋根 0%、外縁が緑 0%・高さ一定の平らな面になった）。
        /// </summary>
        [Test]
        public void RegionTableExtrapolatesWithoutThinSamples(){
            AsteriaCityRegion region=this.BuiltRegion();
            double previous=0;
            foreach(double far in new[]{1.6,3.0,5.0,8.0}){
                region.Lookup(far,out double roof,out double green,out _,out double height,out _);
                Assert.That(height,Is.GreaterThan(previous),$"容積率 {far} の高さは、窓より低い容積率で容積率に比例して増える");
                Assert.That(roof,Is.InRange(0.05,0.6),$"容積率 {far} の屋根");
                Assert.That(green,Is.LessThan(0.5),$"容積率 {far} の緑");
                previous=height;
            }
            previous=0;
            foreach(double far in new[]{70.0,90.0,110.0,140.0}){
                region.Lookup(far,out double roof,out double green,out _,out double height,out _);
                Assert.That(height,Is.GreaterThan(previous),$"容積率 {far} の高さは、窓より高い容積率で容積率に比例して増える");
                Assert.That(roof,Is.InRange(0.05,0.6),$"容積率 {far} の屋根");
                Assert.That(green,Is.LessThan(0.5),$"容積率 {far} の緑");
                previous=height;
            }
        }

        /// <summary>
        /// 粗い計画は中央都市区の円の縁まで値を持つこと（地表のシェーダーは縁の手前 16 km で外側の模様へつなぐので、縁の外へ広げなくてよい）。
        /// 縁から 2 km 以内の歩ける升は、ほぼすべて屋根を持ち、円の外（升の半分より外）は空。
        /// </summary>
        [Test]
        public void RegionPlanReachesTheCentralDistrictEdge(){
            AsteriaCityRegion region=this.BuiltRegion();
            CityGrid g=region.Grid;
            int nearEdge=0,filled=0,outside=0,outsideFilled=0;
            for(int j=0;j<g.Ny;j++){
                for(int i=0;i<g.Nx;i++){
                    g.Center(i,j,out double x,out double y);
                    double r=this.env.SpireDistance(x,y);
                    int k=j*g.Nx+i;
                    if(r>this.env.RegionRadius+g.Cell/2){
                        outside++;
                        if(region.Plan[4*k]!=0||region.Plan[4*k+3]!=0||region.Lights[4*k+1]!=0){outsideFilled++;}
                    }else if(r>=this.env.RegionRadius-2000&&this.env.Walkable(x,y)){
                        nearEdge++;
                        if(region.Plan[4*k]>0){filled++;}
                    }
                }
            }
            Assert.That(nearEdge,Is.GreaterThan(1000),"縁の近くの升");
            Assert.That(filled,Is.GreaterThanOrEqualTo((int)(0.99*nearEdge)),$"縁の近くの升 {nearEdge} のうち屋根のある升 {filled}");
            Assert.That(outside,Is.GreaterThan(1000),"円の外の升");
            Assert.That(outsideFilled,Is.Zero,"円の外に値のある升");
        }

        /// <summary>
        /// 窓の外の粗い計画へ足す細部（AsteriaCityDetail。近隣・街路・街区。地表のシェーダーの AsteriaCityRegionDetail と同じ式）の性質（SCALE-1）:
        /// ・用途の表: 確率の合計が 1、高さの係数の確率で重み付けした平均が 1、近隣の格子は支線の駅の格子（間隔と原点）、大通りの軸は単位ベクトル。
        /// ・画素が模様より大きい（画素 20 km）とき、計画の値のまま（平均はもちろん、画素ごとに一致する）。
        /// ・画素が模様より小さい（8 m）とき、計画の全升の合計（屋根・緑・高さ・灯りの点いた高さ・窓の灯りの倍率）が元の値の合計と合う（平均を変えない）。
        ///   値の範囲: 屋根・緑は 0 以上で、水と合わせて 1 以下。高さは 0 以上。窓の灯りの倍率は 0.4〜1.6。公園（屋根 0・緑あり）と街路（屋根 0・緑なし）がある。
        /// ・決定論: 同じ場所は同じ値（別に作った規則でも）。
        /// </summary>
        [Test]
        public void RegionDetailKeepsTheAveragesAndIsDeterministic(){
            AsteriaCityRegion region=this.BuiltRegion();
            AsteriaCityDetail detail=region.Detail;
            double probability=0,factor=0;
            for(int role=0;role<detail.RoleCount;role++){
                detail.RoleRow(role,out _,out double low,out double high,out double heightFactor);
                Assert.That(low,Is.GreaterThan(0),"街区の下限");
                Assert.That(high,Is.GreaterThanOrEqualTo(low),"街区の上限");
                probability+=detail.RoleProbability(role);
                factor+=detail.RoleProbability(role)*heightFactor;
            }
            Assert.That(probability,Is.EqualTo(1.0).Within(1e-9),"用途の確率の合計");
            Assert.That(factor,Is.EqualTo(1.0).Within(1e-9),"高さの係数の平均");
            Assert.That(detail.ParkShare,Is.GreaterThan(0).And.LessThan(0.5),"公園の近隣の割合");
            Assert.That(detail.Pitch,Is.EqualTo(this.skeleton.SecondarySpacing()),"近隣の格子の間隔");
            Assert.That(detail.OriginX,Is.EqualTo(this.env.Hero.X));
            Assert.That(detail.OriginY,Is.EqualTo(this.env.Hero.Y));
            Assert.That(Math.Sqrt(detail.AxisX*detail.AxisX+detail.AxisY*detail.AxisY),Is.EqualTo(1.0).Within(1e-12),"大通りの軸");

            var other=new AsteriaCityDetail(this.env,this.skeleton);
            CityGrid g=region.Grid;
            var sumIn=new double[4];
            var sumOut=new double[4];
            double gainSum=0;
            int cells=0,parks=0,streets=0,compared=0;
            for(int j=0;j<g.Ny;j++){
                for(int i=0;i<g.Nx;i++){
                    int k=j*g.Nx+i;
                    if(region.Plan[4*k]==0&&region.Plan[4*k+1]==0&&region.Plan[4*k+3]==0){continue;}
                    g.Center(i,j,out double cx,out double cy);
                    double x=cx+(AsteriaCityMath.Unit(i,j,0x5A1)-0.5)*g.Cell,y=cy+(AsteriaCityMath.Unit(i,j,0x5A2)-0.5)*g.Cell;
                    double roof=region.Plan[4*k]/255.0,green=region.Plan[4*k+1]/255.0,water=region.Plan[4*k+2]/255.0,height=region.Plan[4*k+3]/255.0;
                    // 灯りの点いた高さ: この世界では窓に稼働する地区が無い（灯りが 0）ので、灯りの点いた地区を仮定して高さと同じ値を入れる
                    double lit=height;
                    AsteriaCityDetailValues far=detail.Apply(x,y,20000.0,roof,green,water,height,lit);
                    Assert.That(far.Roof,Is.EqualTo(roof).Within(1e-12),$"画素が大きいとき屋根は計画の値 ({i}, {j})");
                    Assert.That(far.Green,Is.EqualTo(green).Within(1e-12),"画素が大きいとき緑");
                    Assert.That(far.Height,Is.EqualTo(height).Within(1e-12),"画素が大きいとき高さ");
                    Assert.That(far.Lit,Is.EqualTo(lit).Within(1e-12),"画素が大きいとき灯り");
                    Assert.That(far.WindowGain,Is.EqualTo(1.0).Within(1e-12),"画素が大きいとき窓の灯りの倍率");
                    AsteriaCityDetailValues near=detail.Apply(x,y,8.0,roof,green,water,height,lit);
                    Assert.That(near.Roof,Is.GreaterThanOrEqualTo(0.0));
                    Assert.That(near.Green,Is.GreaterThanOrEqualTo(0.0));
                    Assert.That(near.Roof+near.Green+water,Is.LessThanOrEqualTo(1.0+1e-9),$"屋根・緑・水の合計 ({i}, {j})");
                    Assert.That(near.Height,Is.GreaterThanOrEqualTo(0.0));
                    Assert.That(near.Lit,Is.EqualTo(near.Height).Within(1e-12),"灯りの点いた高さは高さと同じ係数");
                    Assert.That(near.WindowGain,Is.InRange(0.4-1e-9,1.6+1e-9),"窓の灯りの倍率");
                    sumIn[0]+=roof;sumIn[1]+=green;sumIn[2]+=height;sumIn[3]+=lit;
                    sumOut[0]+=near.Roof;sumOut[1]+=near.Green;sumOut[2]+=near.Height;sumOut[3]+=near.Lit;
                    gainSum+=near.WindowGain;
                    if(roof>0.1&&near.Roof==0){if(near.Green>0.3){parks++;}else if(near.Green==0){streets++;}}
                    cells++;
                    if(compared<2000){
                        AsteriaCityDetailValues again=other.Apply(x,y,8.0,roof,green,water,height,lit);
                        Assert.That(again.Roof==near.Roof&&again.Green==near.Green&&again.Height==near.Height&&again.Lit==near.Lit&&again.WindowGain==near.WindowGain,Is.True,$"同じ場所は同じ値 ({i}, {j})");
                        compared++;
                    }
                }
            }
            Assert.That(cells,Is.GreaterThan(100000),"粗い計画の升");
            // 近隣の用途と公園は乱数なので、合計は標本の揺らぎ（升 25 万のうち近隣は約 6 万）の分だけずれる
            Assert.That(sumOut[0]/sumIn[0],Is.EqualTo(1.0).Within(0.02),"屋根の合計");
            Assert.That(sumOut[1]/sumIn[1],Is.EqualTo(1.0).Within(0.05),"緑の合計");
            Assert.That(sumOut[2]/sumIn[2],Is.EqualTo(1.0).Within(0.02),"高さの合計");
            Assert.That(sumOut[3]/sumIn[3],Is.EqualTo(1.0).Within(0.02),"灯りの点いた高さの合計");
            Assert.That(gainSum/cells,Is.EqualTo(1.0).Within(0.01),"窓の灯りの倍率の平均");
            Assert.That(parks,Is.GreaterThan(0),"公園（屋根が無く緑が広がる近隣）");
            Assert.That(streets,Is.GreaterThan((int)(0.03*cells)),"街路（屋根も緑も無い）");
            TestContext.WriteLine($"細部の合計の比 屋根 {sumOut[0]/sumIn[0]:0.0000} 緑 {sumOut[1]/sumIn[1]:0.0000} 高さ {sumOut[2]/sumIn[2]:0.0000} 灯り {sumOut[3]/sumIn[3]:0.0000} 窓の倍率 {gainSum/cells:0.0000}、公園 {parks}、街路 {streets}（升 {cells}）");
        }

        /// <summary>
        /// 細部の街路の格子が、近隣の中の屋根・緑の平均を変えないこと（SCALE-1）。屋根と緑が多く、街路が占める割合の平均（約 2〜3 割）が計画の舗装の割合より大きい升でも、
        /// 街路の割合を舗装の割合までに抑えるので、街路を引いても引かなくても（画素 20 m と 125 m。どちらも近隣の乱数は同じ）近隣の平均が合う。
        /// </summary>
        [Test]
        public void RegionDetailStreetsKeepTheAverageInsideEachHood(){
            AsteriaCityDetail detail=this.BuiltRegion().Detail;
            double pitch=detail.Pitch;
            foreach((double roof,double green,double water) in new[]{(0.55,0.30,0.0),(0.45,0.10,0.05),(0.25,0.02,0.0)}){
                int hoods=0;
                for(int hi=-10;hi<=10&&hoods<8;hi++){
                    for(int hj=-10;hj<=10&&hoods<8;hj++){
                        double cx=detail.OriginX+hi*pitch*detail.AxisX-hj*pitch*detail.AxisY;
                        double cy=detail.OriginY+hi*pitch*detail.AxisY+hj*pitch*detail.AxisX;
                        // 近隣の中心は中心の街区（街路の上ではない）。屋根が 0 になるのは完全な公園で、街路の格子が無い
                        if(!(detail.Apply(cx,cy,20.0,roof,green,water,0.05,0.05).Roof>0)){continue;}
                        hoods++;
                        double withStreets=0,withoutStreets=0;
                        const int n=80;
                        for(int b=0;b<n;b++){
                            for(int a=0;a<n;a++){
                                double u=((a+0.5)/n-0.5)*pitch,v=((b+0.5)/n-0.5)*pitch;
                                double x=cx+u*detail.AxisX-v*detail.AxisY,y=cy+u*detail.AxisY+v*detail.AxisX;
                                withStreets+=detail.Apply(x,y,20.0,roof,green,water,0.05,0.05).Roof;
                                withoutStreets+=detail.Apply(x,y,125.0,roof,green,water,0.05,0.05).Roof;
                            }
                        }
                        Assert.That(withStreets/withoutStreets,Is.EqualTo(1.0).Within(0.02),$"近隣 ({hi}, {hj}) の屋根の平均（屋根 {roof}、緑 {green}、水 {water}）");
                    }
                }
                Assert.That(hoods,Is.EqualTo(8),"調べた近隣の数");
            }
        }

        private const string ShaderDirectory="Assets/Omni/Development/Asteria/Shaders/Common/";

        /// <summary>コメントを取り、空白の並びを 1 つの空白にして前後を削る（Tools/Generate-AsteriaCityDetailMirror.py の normalize と同じ）。</summary>
        private static string NormalizeShader(string text){
            text=Regex.Replace(text,@"/\*.*?\*/","",RegexOptions.Singleline);
            text=Regex.Replace(text,@"//[^\n]*","");
            return Regex.Replace(text,@"\s+"," ").Trim();
        }

        /// <summary>鏡（AsteriaCityDetailShaderMirror）が写した HLSL の、今の指紋（関数は署名の行から行頭の } の行まで。#define は右辺の文字列）。</summary>
        private static string CurrentShaderFingerprint(){
            var items=new List<string>();
            foreach(string[] source in AsteriaCityDetailShaderMirror.Sources){
                string text=File.ReadAllText(ShaderDirectory+source[0]).Replace("\r\n","\n");
                for(int k=1;k<source.Length;k++){
                    int start=text.IndexOf(source[k],StringComparison.Ordinal);
                    Assert.That(start,Is.GreaterThanOrEqualTo(0),$"{source[0]} に {source[k]} が無い");
                    int end=text.IndexOf("\n}\n",start,StringComparison.Ordinal);
                    Assert.That(end,Is.GreaterThan(start),$"{source[0]} の {source[k]} の終わり（行頭の }}）が無い");
                    items.Add(NormalizeShader(text.Substring(start,end+3-start)));
                }
            }
            foreach(string[] define in AsteriaCityDetailShaderMirror.Defines){
                string text=File.ReadAllText(ShaderDirectory+define[0]);
                Match m=Regex.Match(text,@"#define "+define[1]+@"[ \t]+(\S+)");
                Assert.That(m.Success,Is.True,$"{define[0]} に #define {define[1]} が無い");
                items.Add(define[1]+"="+m.Groups[1].Value);
            }
            using(SHA256 sha=SHA256.Create()){
                var hex=new StringBuilder();
                foreach(byte b in sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n",items)))){hex.Append(b.ToString("x2"));}
                return hex.ToString();
            }
        }

        /// <summary>
        /// 地表のシェーダーの AsteriaCityRegionDetail が、C# 版（AsteriaCityDetail.Apply）と同じ式であること（SCALE-1: 遠景の平均は、シェーダーが C# 版と同じ式であることに依る）。
        /// HLSL は EditMode から呼べないので、本文を機械的に C#（float32）へ写した鏡（AsteriaCityDetailShaderMirror。Tools/Generate-AsteriaCityDetailMirror.py が作る）を、同じ標本で比べる。
        /// 鏡の元にした HLSL（対象の関数と定数）が今の HLSL と同じことも確かめる。違えば、HLSL を変えたのに鏡を作り直していない（C# 版との一致を確かめていない）。
        /// 標本は、粗い計画の升の値と画素の大きさ（2 m〜6 km）の組と、屋根・緑・水の多い入力（実際の計画では出にくい分岐用）。
        /// float32 と double の違いで、街区・近隣の境の標本だけ番号が 1 ずれて値が大きく違うことがあるので、食い違う標本は 0.2% まで許す（体系的な食い違いは全体に出る）。
        /// </summary>
        [Test]
        public void RegionDetailShaderMirrorMatchesTheCSharp(){
            string fingerprint=CurrentShaderFingerprint();
            Assert.That(fingerprint,Is.EqualTo(AsteriaCityDetailShaderMirror.SourceFingerprint),
                "地表のシェーダー（AsteriaCityRegionDetail と、それが使う関数・定数）が、鏡の元の HLSL と違う。C# 版（AsteriaCityDetail.Apply）と同じ式か確かめ、"
                +"python Tools/Generate-AsteriaCityDetailMirror.py で鏡を作り直してから、この試験をもう一度実行する（今の指紋 "+fingerprint+"）");
            AsteriaCityRegion region=this.BuiltRegion();
            AsteriaCityDetail detail=region.Detail;
            // シェーダーへ渡す値は AsteriaCity と同じ AsteriaCityDetail.ShaderValues、種は AsteriaShading が渡す AsteriaLayout.Seed
            detail.ShaderValues(out float[] frame,out float[] parameters,out float[] roles);
            AsteriaCityDetailShaderMirror.Configure(this.layout.Seed,frame,parameters,roles);

            CityGrid g=region.Grid;
            double[] footprints={2.0,5.0,10.0,25.0,60.0,125.0,300.0,800.0,2500.0,6000.0};
            var samples=new List<double[]>();   // x, y, footprint, roof, green, water, height, lit
            int dataCells=0;
            for(int k=0;k<g.Nx*g.Ny;k++){
                if(region.Plan[4*k]!=0||region.Plan[4*k+1]!=0||region.Plan[4*k+3]!=0){dataCells++;}
            }
            int stride=Math.Max(1,dataCells/5000),seen=0;
            for(int j=0;j<g.Ny;j++){
                for(int i=0;i<g.Nx;i++){
                    int k=j*g.Nx+i;
                    if(region.Plan[4*k]==0&&region.Plan[4*k+1]==0&&region.Plan[4*k+3]==0){continue;}
                    if(seen++%stride!=0){continue;}
                    g.Center(i,j,out double cx,out double cy);
                    double height=region.Plan[4*k+3]/255.0;
                    // 灯りの点いた高さは、この世界の窓の外に稼働する地区が無い（灯りが 0）ので、4 分の 3 の標本に高さと同じ値を入れる
                    samples.Add(new[]{cx+(AsteriaCityMath.Unit(i,j,0x5A1)-0.5)*g.Cell,cy+(AsteriaCityMath.Unit(i,j,0x5A2)-0.5)*g.Cell,footprints[samples.Count%footprints.Length],
                                      region.Plan[4*k]/255.0,region.Plan[4*k+1]/255.0,region.Plan[4*k+2]/255.0,height,samples.Count%4==0?0.0:height});
                }
            }
            int planSamples=samples.Count;
            // 屋根・緑・水の多い入力（街路の割合が舗装の割合を超える升、水の升、緑が上限を超える升）
            for(int n=0;n<2000;n++){
                double roof=0.9*AsteriaCityMath.Unit(n,0x6B1),green=(1.0-roof)*AsteriaCityMath.Unit(n,0x6B2)*(n%5==0?1.0:0.5);
                double water=n%7==0?(1.0-roof-green)*AsteriaCityMath.Unit(n,0x6B3):0.0;
                double height=0.8*AsteriaCityMath.Unit(n,0x6B4);
                samples.Add(new[]{g.X0+g.Nx*g.Cell*AsteriaCityMath.Unit(n,0x6B5),g.Y0+g.Ny*g.Cell*AsteriaCityMath.Unit(n,0x6B6),footprints[n%footprints.Length],
                                  roof,green,water,height,n%3==0?0.0:height*AsteriaCityMath.Unit(n,0x6B7)});
            }
            Assert.That(planSamples,Is.GreaterThan(3000),"粗い計画の升の標本");

            const double Tolerance=6e-3;
            var worst=new double[5];
            var examples=new List<string>();
            int mismatched=0,active=0;
            foreach(double[] v in samples){
                AsteriaCityDetailValues c=detail.Apply(v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7]);
                AsteriaCityDetailShaderMirror.Run(v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7],out double roofM,out double greenM,out double heightM,out double litM,out double gainM);
                double[] d={Math.Abs(roofM-c.Roof),Math.Abs(greenM-c.Green),Math.Abs(heightM-c.Height),Math.Abs(litM-c.Lit),Math.Abs(gainM-c.WindowGain)};
                bool bad=false;
                for(int q=0;q<5;q++){
                    if(d[q]>Tolerance){bad=true;}
                    // 食い違いの標本は最大値に含めない（境の標本の番号のずれは別に数える）
                }
                if(bad){
                    mismatched++;
                    if(examples.Count<6){
                        examples.Add($"({v[0]:0.0}, {v[1]:0.0}) 画素 {v[2]} 入力 屋根 {v[3]:0.000} 緑 {v[4]:0.000} 水 {v[5]:0.000} 高さ {v[6]:0.000} 灯り {v[7]:0.000}: "
                                     +$"C# 屋根 {c.Roof:0.0000} 緑 {c.Green:0.0000} 高さ {c.Height:0.0000} 灯り {c.Lit:0.0000} 窓 {c.WindowGain:0.0000} / 鏡 {roofM:0.0000} {greenM:0.0000} {heightM:0.0000} {litM:0.0000} {gainM:0.0000}");
                    }
                }else{
                    for(int q=0;q<5;q++){worst[q]=Math.Max(worst[q],d[q]);}
                }
                if(c.WindowGain!=1.0||c.Roof!=v[3]){active++;}
            }
            Assert.That(active,Is.GreaterThan(samples.Count/3),"細部が働く標本（画素が模様より小さい）");
            Assert.That(mismatched,Is.LessThanOrEqualTo(samples.Count/500),$"C# 版とシェーダーの鏡が食い違う標本 {mismatched}/{samples.Count}:\n"+string.Join("\n",examples));
            TestContext.WriteLine($"シェーダーの鏡と C# 版: 標本 {samples.Count}（粗い計画の升 {planSamples}）、食い違い {mismatched}、最大の差 屋根 {worst[0]:0.0e+0} 緑 {worst[1]:0.0e+0} 高さ {worst[2]:0.0e+0} 灯り {worst[3]:0.0e+0} 窓 {worst[4]:0.0e+0}");
        }

        /// <summary>
        /// 近景の区画のメッシュの UV2: 建物の壁は路地の狭さ（AsteriaCityModel.OcclusionOpen〜1）・建物の種・色温度の寄せ（0〜1）を持ち、
        /// 壁の足元（高さ 0 付近）から上へ高さが増える。屋根は暗くせず（0）、公園・広場・回廊・運河は線の灯りの印（−2）。
        /// 名所の塔のまわりの区画で、細い隙間や中庭に面した壁（0.8 以上）と、街路に面した壁の両方がある。
        /// </summary>
        [Test]
        public void TileMeshCarriesOcclusionAndLightValues(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            var layout=new AsteriaLayout(world);
            var window=(Dictionary<string,object>)this.fixture["window"];
            var center=(List<object>)window["center"];
            var model=new AsteriaCityModel(world,new AsteriaHeightSource(world,layout),new CityPoint((double)center[0],(double)center[1]),(double)window["size"]);
            AsteriaCityModel.TileOf(model.Environment.Hero.X+1500,model.Environment.Hero.Y+1500,out int ix,out int iy);
            UnityEngine.Mesh mesh=model.BuildTile(ix,iy,out _).Build("CityTileTest",0);
            try{
                var parts=new List<UnityEngine.Vector2>();
                var extras=new List<UnityEngine.Vector4>();
                mesh.GetUVs(1,parts);
                mesh.GetUVs(2,extras);
                Assert.That(extras.Count,Is.EqualTo(mesh.vertexCount),"UV2 はすべての頂点にある");
                int walls=0,narrow=0,open=0,ground=0;
                for(int k=0;k<extras.Count;k++){
                    UnityEngine.Vector4 e=extras[k];
                    int part=UnityEngine.Mathf.RoundToInt(parts[k].x);
                    if(e.y<-1.5f){ground++;continue;}
                    if(part!=(int)AsteriaPart.Structure||parts[k].y==0){Assert.That(e.y,Is.EqualTo(0),"屋根は暗くしない");continue;}
                    walls++;
                    Assert.That(e.y,Is.InRange(AsteriaCityModel.OcclusionOpen-1e-4,1+1e-4),"路地の狭さ");
                    Assert.That(e.z,Is.InRange(0f,1f),"建物の種");
                    Assert.That(e.w,Is.InRange(0f,1f),"色温度の寄せ");
                    Assert.That(e.x,Is.GreaterThan(-AsteriaCityModel.FootingDepth-1),"足元からの高さ");
                    if(e.y>=0.8f){narrow++;}
                    if(e.y<=0.65f){open++;}
                }
                Assert.That(walls,Is.GreaterThan(1000),"壁の頂点");
                Assert.That(narrow,Is.GreaterThan(0),"細い隙間や中庭に面した壁");
                Assert.That(open,Is.GreaterThan(0),"街路や広場に面した壁");
                Assert.That(ground,Is.GreaterThan(0),"公園・広場・回廊・運河の印");
            }finally{
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }
    }
}
