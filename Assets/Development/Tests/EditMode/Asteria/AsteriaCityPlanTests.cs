using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 都市の生成の C# 版（Runtime/City）が、基準実装（仕様/Asteria/city/）と同じ都市を作ることを確かめます。
    /// 参照値は Fixtures/AsteriaCityReference.json（仕様/Asteria/city/make_city_fixture.py が生成。窓は名所の塔を中心にした 8 km 四方）。
    /// 番号・種類・型は完全一致、位置・長さ・高さは 1e-6 m 以内。
    /// </summary>
    public sealed class AsteriaCityPlanTests{
        private const string FixturePath="Assets/Development/Tests/EditMode/Asteria/Fixtures/AsteriaCityReference.json";
        private Dictionary<string,object> fixture;
        private AsteriaCityEnvironment env;
        private AsteriaCitySkeleton skeleton;
        private AsteriaCityCorridors corridors;
        private AsteriaCityDistricts districts;
        private AsteriaCityBlocks blocks;
        private double trunkWidth;
        private AsteriaLayout layout;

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
        /// 窓の外の粗い計画（段 2、AsteriaCityRegion）が窓の中の詳しいラスタと同じ平均を表すこと（SCALE-1）:
        /// 窓の中の升で、建物の体積の合計・屋根と広場の割合の合計が 15% 以内、灯りの点いた体積の合計が 25% 以内、灯りの有無（最寄りの幹線の駅の地区の稼働）が詳しいラスタと 6 割以上一致、
        /// 幹線の軌道のある升には線の灯りがあり、歩けない所と中央都市区の外は空。
        /// </summary>
        [Test]
        public void RegionPlanAgreesWithTheFineRasterInsideTheWindow(){
            var fine=new AsteriaCityRaster(this.env,this.skeleton,this.corridors,this.blocks,this.districts.Grid,this.trunkWidth);
            var region=new AsteriaCityRegion(this.env,this.skeleton,this.layout,fine,this.trunkWidth);
            region.Build();
            Assert.That(region.Done);
            CityGrid rg=region.Grid,fg=fine.Grid;
            var diff=new Diff();
            double fineVolume=0,coarseVolume=0,fineRoof=0,coarseRoof=0,fineLitTotal=0,coarseLitTotal=0;
            int cells=0,agree=0,lineCells=0,lineLit=0;
            int ratio=(int)Math.Round(rg.Cell/fg.Cell);
            for(int j=0;j<rg.Ny;j++){
                for(int i=0;i<rg.Nx;i++){
                    rg.Center(i,j,out double x,out double y);
                    int k=j*rg.Nx+i;
                    bool walk=this.env.Walkable(x,y)&&this.env.SpireDistance(x,y)<=this.env.RegionRadius+rg.Cell/2;
                    if(!walk){diff.Check(region.Plan[4*k]==0&&region.Plan[4*k+3]==0&&region.Lights[4*k]==0,$"歩けない升 ({i}, {j}) に値がある");}
                    // 升が窓の中に収まっているか
                    double x0=x-rg.Cell/2,y0=y-rg.Cell/2;
                    if(x0<fg.X0||y0<fg.Y0||x0+rg.Cell>fg.X1||y0+rg.Cell>fg.Y1||!walk){continue;}
                    int fi0=(int)Math.Round((x0-fg.X0)/fg.Cell),fj0=(int)Math.Round((y0-fg.Y0)/fg.Cell);
                    double volume=0,roof=0,lit=0;
                    for(int b=0;b<ratio;b++){
                        for(int a=0;a<ratio;a++){
                            volume+=fine.Value(fi0+a,fj0+b,3);roof+=fine.Value(fi0+a,fj0+b,0);lit+=fine.Value(fi0+a,fj0+b,4);
                        }
                    }
                    volume/=ratio*ratio;roof/=ratio*ratio;lit/=ratio*ratio;
                    fineVolume+=volume;coarseVolume+=region.Plan[4*k+3]/255.0;
                    fineRoof+=roof;coarseRoof+=region.Plan[4*k]/255.0;
                    fineLitTotal+=lit;coarseLitTotal+=region.Lights[4*k]/255.0;
                    cells++;
                    bool fineLit=lit>0.5*volume&&volume>0.02;
                    bool coarseLit=region.Lights[4*k]>0;
                    if(volume>0.02){if(fineLit==coarseLit){agree++;}}
                    if(region.Lights[4*k+1]>0){lineCells++;if(region.Lights[4*k+1]>=1){lineLit++;}}
                }
            }
            Assert.That(cells,Is.GreaterThan(100),"窓の中の升");
            diff.Check(Math.Abs(coarseVolume/fineVolume-1)<0.15,$"体積の合計 粗い {coarseVolume:0.0} 詳しい {fineVolume:0.0}");
            diff.Check(Math.Abs(coarseRoof/fineRoof-1)<0.15,$"屋根と広場の合計 粗い {coarseRoof:0.0} 詳しい {fineRoof:0.0}");
            // 灯りの点いた体積の合計（遠景で見えるのは合計）。升ごとの有無は、最寄りの駅の領域と歩行距離で決まる実際の地区が境でずれるので 6 割以上
            diff.Check(Math.Abs(coarseLitTotal-fineLitTotal)<=0.25*Math.Max(coarseLitTotal,fineLitTotal)+1e-9,$"灯りの点いた体積の合計 粗い {coarseLitTotal:0.0} 詳しい {fineLitTotal:0.0}");
            diff.Check(agree>=0.6*cells,$"灯りの有無の一致 {agree}/{cells}");
            diff.Check(lineCells>0,"幹線の線の灯りの升がない");
            diff.AssertNone("粗い計画");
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
