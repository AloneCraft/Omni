using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// キットの外装（AsteriaKitFacade）の契約。実際の都市の建物は公称の 0.5〜9 倍なので、トリムシートの規則で箱へ実寸に敷く（DevelopmentDocs/Plans/AsteriaBlenderKit.md「統合」）。
    /// 幾何（寸法ちょうど・外へ WallOutset）、UV の規則（v は帯の中だけ、u は 32 m）、階の帯の選び方、決定論、実際の都市の区画での外装。
    /// </summary>
    public sealed class AsteriaKitFacadeTests{
        private static readonly AsteriaKitCatalog.FacadeStyle Style=new AsteriaKitCatalog.FacadeStyle{Wall=(int)AsteriaKitFacade.Band.CurtainA,Top=(int)AsteriaKitFacade.Band.Panels,TopFloors=2,Plinth=(int)AsteriaKitFacade.Band.Plinth,Roof=(int)AsteriaKitFacade.Band.Circuit};

        private static (Vector3[] bottom,Vector3[] top) Box(float w,float d,float h,float z0=0f){
            float hx=w/2,hz=d/2;
            var b=new[]{new Vector3(-hx,z0,-hz),new Vector3(hx,z0,-hz),new Vector3(hx,z0,hz),new Vector3(-hx,z0,hz)};
            var t=b.Select(p=>new Vector3(p.x,h,p.z)).ToArray();
            return (b,t);
        }

        private static Mesh Build(Action<AsteriaMeshKit> add){
            var kit=new AsteriaMeshKit();
            add(kit);
            return kit.Build("test",0);
        }

        private static int Triangles(Mesh mesh)=>(int)(mesh.GetIndexCount(0)/3);

        /// <summary>区画の外装を最後まで作り、出来たチャンクのメッシュを全部返す（予算 0 の Step で、箱 1 つずつ）。steps は Step の回数。</summary>
        private static List<Mesh> BuildChunks(AsteriaCityModel.TileShellBuilder builder,double budget,out int steps){
            var meshes=new List<Mesh>();
            steps=0;
            while(!builder.Done||builder.HasChunk){
                if(!builder.Done){builder.Step(budget);steps++;}
                while(builder.TryTakeChunk(out AsteriaMeshKit kit)){meshes.Add(kit.Build("chunk"+meshes.Count,0));}
                if(steps>200000){Assert.Fail("終わらない");}
            }
            return meshes;
        }

        private static void DestroyAll(List<Mesh> meshes){foreach(Mesh m in meshes){UnityEngine.Object.DestroyImmediate(m);}}

        [TestCase("tower","Tower")][TestCase("slab","Slab")][TestCase("court","Court")][TestCase("stepcourt","StepCourt")][TestCase("block","Block")]
        [TestCase("terrace","Terrace")][TestCase("campus","Campus")][TestCase("civic","Civic")][TestCase("hall","Hall")][TestCase("works","Works")]
        public void KitTypeNamesMatchTheKit(string grammar,string kit){
            Assert.AreEqual(kit,AsteriaKitFacade.KitType(grammar));
        }

        [Test]
        public void BandVRangesStayInsideTheirBandAndNeverTouchNeighbours(){
            for(int band=0;band<AsteriaKitFacade.BandCount;band++){
                Vector2 v=AsteriaKitFacade.VRange(band);
                Assert.Greater(v.x,band/8f,"下の余白 "+band);
                Assert.Less(v.y,(band+1)/8f,"上の余白 "+band);
                Assert.AreEqual(AsteriaKitFacade.BandPad/8f,v.x-band/8f,1e-6f);
                Vector2 part=AsteriaKitFacade.VRange(band,0.25f,0.75f);
                Assert.Greater(part.x,v.x);Assert.Less(part.y,v.y);
            }
        }

        [Test]
        public void FloorsRoundTheHeightAndNeverDropBelowOne(){
            Assert.AreEqual(1,AsteriaKitFacade.Floors(0.5f));
            Assert.AreEqual(1,AsteriaKitFacade.Floors(5f));
            Assert.AreEqual(25,AsteriaKitFacade.Floors(100f));
            Assert.AreEqual(88,AsteriaKitFacade.Floors(350f));
            Assert.AreEqual(750,AsteriaKitFacade.Floors(3000f));
        }

        [Test]
        public void OffsetIsAMultipleOfTwoMetresInsideTheSheetAndStable(){
            for(int a=0;a<4;a++){
                for(int f=0;f<64;f++){
                    float u=AsteriaKitFacade.OffsetU(123456789L,a,f);
                    Assert.That(u,Is.InRange(0f,1f-1e-6f));
                    float metres=u*AsteriaKitFacade.SheetMeters;
                    Assert.AreEqual(Mathf.Round(metres/2f)*2f,metres,1e-3f,"2 m の倍数");
                    Assert.AreEqual(u,AsteriaKitFacade.OffsetU(123456789L,a,f),"同じ入力は同じずれ");
                }
            }
            var distinct=new HashSet<float>();
            for(int f=0;f<64;f++){distinct.Add(AsteriaKitFacade.OffsetU(99L,0,f));}
            Assert.Greater(distinct.Count,6,"階ごとにずれが散る（灯りの並びが縦に揃わない）");
        }

        [Test]
        public void DressesEveryFloorToTheExactBoxHeightWithOutset(){
            var (b,t)=Box(60f,40f,100f);
            Mesh mesh=Build(k=>AsteriaKitFacade.AddBox(k,b,t,true,42L,Style));
            try{
                // 壁 4 面 × 25 階 × 2 + 屋根の帯 × 2。屋根は壁と同じく外へ出る（40 + 0.8 m の奥行き）ので ceil(40.8 / 4) = 11 帯（最後の 1 帯は 0.8 m）
                Assert.AreEqual(4*25*2+11*2,Triangles(mesh));
                Bounds bounds=mesh.bounds;
                float o=AsteriaKitFacade.WallOutset;
                Assert.AreEqual(60f+2*o,bounds.size.x,1e-3f);
                Assert.AreEqual(40f+2*o,bounds.size.z,1e-3f);
                Assert.AreEqual(100f+AsteriaKitFacade.RoofLift,bounds.max.y,1e-3f,"屋根は箱の上端より RoofLift だけ上");
                Assert.AreEqual(0f,bounds.min.y,1e-4f);
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void FloorBandsAreChosenAsPlinthWallAndTopFloors(){
            var (b,t)=Box(30f,30f,40f);   // 10 階
            Mesh mesh=Build(k=>AsteriaKitFacade.AddBox(k,b,t,true,7L,Style));
            try{
                Vector3[] vertices=mesh.vertices;
                Vector2[] uv=mesh.uv;
                int[] indices=mesh.triangles;
                var bandByFloor=new Dictionary<int,HashSet<int>>();
                for(int i=0;i<indices.Length;i+=3){
                    // 三角形の重心で階と帯を決める（階の境界の頂点に惑わされない）
                    Vector3 p=(vertices[indices[i]]+vertices[indices[i+1]]+vertices[indices[i+2]])/3f;
                    if(p.y>=40f){continue;}                              // 屋根は除く（壁だけ）
                    int floor=(int)(p.y/4f);
                    float v=(uv[indices[i]].y+uv[indices[i+1]].y+uv[indices[i+2]].y)/3f;
                    if(!bandByFloor.TryGetValue(floor,out HashSet<int> set)){set=new HashSet<int>();bandByFloor.Add(floor,set);}
                    set.Add(Mathf.FloorToInt(v*8f));
                }
                CollectionAssert.AreEquivalent(new[]{(int)AsteriaKitFacade.Band.Plinth},bandByFloor[0],"地上階は基部の帯だけ");
                for(int f=1;f<8;f++){CollectionAssert.AreEquivalent(new[]{(int)AsteriaKitFacade.Band.CurtainA},bandByFloor[f],"階 "+f+" は壁の帯だけ");}
                CollectionAssert.AreEquivalent(new[]{(int)AsteriaKitFacade.Band.Panels},bandByFloor[8],"最上部 2 階（8・9）は機械階の帯だけ");
                CollectionAssert.AreEquivalent(new[]{(int)AsteriaKitFacade.Band.Panels},bandByFloor[9]);
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void ElevatedBoxesAreNotGivenAPlinth(){
            var (b,t)=Box(30f,30f,40f,z0:20f);   // 地上階ではない箱（基壇の上の塔身など）。ground=false
            Mesh mesh=Build(k=>AsteriaKitFacade.AddBox(k,b,t,false,7L,Style));
            try{
                foreach(Vector2 uv in mesh.uv){Assert.AreNotEqual((int)AsteriaKitFacade.Band.Plinth,Mathf.FloorToInt(uv.y*8f),"地上階でない箱に基部の帯は使わない");}
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void EveryVertexUvStaysInsideItsBandVerticallyForAllStyles(){
            for(int wall=0;wall<AsteriaKitFacade.BandCount;wall++){
                var style=new AsteriaKitCatalog.FacadeStyle{Wall=wall,Top=(wall+1)%8,TopFloors=1,Plinth=(wall+2)%8,Roof=(wall+3)%8};
                var (b,t)=Box(77f,33f,91f);
                Mesh mesh=Build(k=>AsteriaKitFacade.AddBox(k,b,t,true,5L,style));
                try{
                    foreach(Vector2 uv in mesh.uv){
                        Assert.That(uv.y,Is.InRange(0f,1f),"wall "+wall);
                        Assert.IsFalse(float.IsNaN(uv.x)||float.IsInfinity(uv.x));
                        int band=Mathf.FloorToInt(uv.y*8f);
                        Vector2 range=AsteriaKitFacade.VRange(band);
                        Assert.That(uv.y,Is.InRange(range.x-1e-5f,range.y+1e-5f),"v は帯の余白の内側（隣の帯が混ざらない）");
                    }
                }finally{UnityEngine.Object.DestroyImmediate(mesh);}
            }
        }

        [Test]
        public void LongWallsAreSplitAtMaxEdgeSoTheRadialWarpFollowsTheirShape(){
            var (b,t)=Box(450f,30f,12f);
            var kit=new AsteriaMeshKit();
            AsteriaKitFacade.AddBox(kit,b,t,false,1L,Style);
            Mesh mesh=kit.Build("test",0);
            try{
                // 450 m の壁は 200 m 以下の 3 つに分かれる（3 階 × 2 面 × 3 分割 + 短い面 + 屋根）
                Assert.Greater(Triangles(mesh),3*(2*3+2)*2,"長い辺は分割される");
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void SameInputGivesTheSameMesh(){
            var (b,t)=Box(50f,50f,60f);
            Mesh m1=Build(k=>AsteriaKitFacade.AddBox(k,b,t,true,11L,Style));
            Mesh m2=Build(k=>AsteriaKitFacade.AddBox(k,b,t,true,11L,Style));
            Mesh m3=Build(k=>AsteriaKitFacade.AddBox(k,b,t,true,12L,Style));
            try{
                CollectionAssert.AreEqual(m1.uv,m2.uv);
                CollectionAssert.AreEqual(m1.vertices,m2.vertices);
                CollectionAssert.AreNotEqual(m1.uv,m3.uv,"種が違えば灯りの並びが違う");
            }finally{UnityEngine.Object.DestroyImmediate(m1);UnityEngine.Object.DestroyImmediate(m2);UnityEngine.Object.DestroyImmediate(m3);}
        }

        // ---- 実際の都市の区画 -----------------------------------------------------------------------

        private static AsteriaKitCatalog SyntheticCatalog(int variantsPerType){
            var catalog=ScriptableObject.CreateInstance<AsteriaKitCatalog>();
            catalog.Tier="test";
            foreach(string type in new[]{"tower","slab","court","stepcourt","block","terrace","campus","civic","hall","works"}){
                var entry=new AsteriaKitCatalog.TypeEntry{Type=AsteriaKitFacade.KitType(type),Placement=AsteriaKitCatalog.FacadePlacement,MasterVariants=4};
                for(int v=0;v<variantsPerType;v++){
                    entry.Variants.Add(new AsteriaKitCatalog.Variant{Index=v,Style=new AsteriaKitCatalog.FacadeStyle{Wall=v%4,Top=(int)AsteriaKitFacade.Band.Panels,TopFloors=v%2,Plinth=(int)AsteriaKitFacade.Band.Plinth,Roof=(int)AsteriaKitFacade.Band.Circuit}});
                }
                catalog.Types.Add(entry);
            }
            return catalog;
        }

        private static AsteriaCityModel Model(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            AsteriaNode demo=world.Node("city","plan","demo");
            double[] center=demo.Numbers("center");
            double size=demo.Number("size")+2*demo.Number("margin");
            return new AsteriaCityModel(world,new AsteriaHeightSource(world,new AsteriaLayout(world)),new CityPoint(center[0],center[1]),size);
        }

        [Test]
        public void ARealTileShellDressesEveryBuildingAndStaysWithinTheBaseTileBounds(){
            AsteriaCityModel model=Model();
            AsteriaKitCatalog catalog=SyntheticCatalog(4);
            try{
                Assert.IsTrue(model.TryNearestBuildingTile(model.Environment.Hero.X,model.Environment.Hero.Y,AsteriaCity.DetailMinimumBuildings,out int ix,out int iy));
                AsteriaMeshKit baseKit=model.BuildTile(ix,iy,out AsteriaLocalFrame baseFrame);
                Mesh baseMesh=baseKit.Build("base",0);
                try{
                    AsteriaCityModel.TileShellBuilder builder=model.BeginTileShell(ix,iy,catalog);
                    List<Mesh> chunks=BuildChunks(builder,0.0,out int steps);
                    try{
                        Assert.Greater(steps,builder.Dressed+builder.Skipped,"予算 0 では 1 回の Step が箱 1 つだけ進む（複数の箱の建物があるので、建物の数より多く呼ばれる）= 1 棟の途中でも止められる");
                        Assert.Greater(builder.Dressed,0);
                        Assert.AreEqual(0,builder.Skipped,"全部の型・変種がカタログにある");
                        Assert.Greater(chunks.Count,1,"区画は複数のメッシュ（チャンク）に分かれる（1 つにすると生成・転送で 1 フレームが数百 ms 止まる）");
                        int triangles=0;
                        Bounds baseBounds=baseMesh.bounds;
                        baseBounds.Expand(2*(AsteriaKitFacade.WallOutset+AsteriaKitFacade.RoofLift)+0.5f);
                        foreach(Mesh mesh in chunks){
                            triangles+=Triangles(mesh);
                            Assert.Less(mesh.vertexCount,AsteriaCityModel.TileShellBuilder.ChunkVertices+30000,"チャンクの頂点は目安を（建物 1 棟ぶんしか）超えない");
                            foreach(Vector3 p in mesh.vertices){Assert.IsFalse(float.IsNaN(p.x)||float.IsNaN(p.y)||float.IsNaN(p.z));}
                            foreach(Vector2 uv in mesh.uv){Assert.That(uv.y,Is.InRange(0f,1f));}
                            // 外装は基本の区画の箱の上に重なる（外へ WallOutset、上へ RoofLift）ので、範囲は基本の区画の範囲を少しだけ超える
                            Assert.IsTrue(baseBounds.Contains(mesh.bounds.min)&&baseBounds.Contains(mesh.bounds.max),"外装は基本の区画の範囲に収まる");
                        }
                        Assert.Greater(triangles,builder.Dressed*100,"1 棟あたり数百〜数千の三角形（実際の建物は平均 40 階前後）");
                    }finally{DestroyAll(chunks);}
                }finally{UnityEngine.Object.DestroyImmediate(baseMesh);}
            }finally{UnityEngine.Object.DestroyImmediate(catalog);}
        }

        [Test]
        public void ATileShellSkipsBuildingsWhoseTypeIsNotInTheCatalogInsteadOfFailing(){
            AsteriaCityModel model=Model();
            AsteriaKitCatalog catalog=SyntheticCatalog(2);
            catalog.Types.RemoveAll(t=>t.Type=="Court");
            try{
                Assert.IsTrue(model.TryNearestBuildingTile(model.Environment.Hero.X,model.Environment.Hero.Y,AsteriaCity.DetailMinimumBuildings,out int ix,out int iy));
                AsteriaCityModel.TileShellBuilder builder=model.BeginTileShell(ix,iy,catalog);
                List<Mesh> chunks=BuildChunks(builder,double.PositiveInfinity,out _);
                DestroyAll(chunks);
                Assert.IsTrue(builder.Done);
                Assert.Greater(builder.Skipped,0,"court が無いので、その建物は外装を敷かない（基本の区画の箱が残る）");
                Assert.Greater(builder.Dressed,0);
            }finally{UnityEngine.Object.DestroyImmediate(catalog);}
        }

        [Test]
        public void TheTierChangesOnlyWhichBandsDressABuildingNeverItsShapeOrPlacement(){
            AsteriaCityModel model=Model();
            AsteriaKitCatalog full=SyntheticCatalog(4);
            AsteriaKitCatalog web=SyntheticCatalog(2);
            try{
                Assert.IsTrue(model.TryNearestBuildingTile(model.Environment.Hero.X,model.Environment.Hero.Y,AsteriaCity.DetailMinimumBuildings,out int ix,out int iy));
                (List<Vector3> vertices,List<Vector2> uvs) Shell(AsteriaKitCatalog c){
                    List<Mesh> chunks=BuildChunks(model.BeginTileShell(ix,iy,c),double.PositiveInfinity,out _);
                    var v=new List<Vector3>();var u=new List<Vector2>();
                    foreach(Mesh m in chunks){v.AddRange(m.vertices);u.AddRange(m.uv);}
                    DestroyAll(chunks);
                    return (v,u);
                }
                var a=Shell(full);
                var b=Shell(web);
                // 形（頂点）は箱の寸法から決まり、ティア（採用する変種の数）に依らない。変わるのは、どの帯（uv の v）で壁を敷くかだけ。
                CollectionAssert.AreEqual(a.vertices,b.vertices,"ティアは建物の形・配置を変えない");
                CollectionAssert.AreNotEqual(a.uvs,b.uvs,"採用する変種が違えば帯の選び方が違う");
            }finally{UnityEngine.Object.DestroyImmediate(full);UnityEngine.Object.DestroyImmediate(web);}
        }

        // ---- 近景の細部（各階の縁の出っ張り・縦のフィン）-----------------------------------------------

        private static readonly AsteriaKitCatalog.FacadeStyle FinStyle=new AsteriaKitCatalog.FacadeStyle{Wall=(int)AsteriaKitFacade.Band.Fins,Top=(int)AsteriaKitFacade.Band.Panels,TopFloors=2,Plinth=(int)AsteriaKitFacade.Band.Plinth,Roof=(int)AsteriaKitFacade.Band.Circuit};

        private static Mesh Near(AsteriaKitCatalog.FacadeStyle style,float w,float d,float h,float low,float high,long seed=3L){
            var (b,t)=Box(w,d,h);
            return Build(k=>AsteriaKitFacade.AddNearDetail(k,b,t,true,seed,style,low,high));
        }

        [Test]
        public void NearLedgesSitOutsideTheShellWallAtEveryFloorBoundaryAndNowhereElse(){
            // 20 x 20 x 100 m = 25 階。床の境は 4 m ごとに 24 か所（地面と屋上は作らない）
            Mesh mesh=Near(Style,20f,20f,100f,0f,100f);
            try{
                float wall=10f+AsteriaKitFacade.WallOutset;
                foreach(Vector3 p in mesh.vertices){
                    Assert.GreaterOrEqual(Mathf.Max(Mathf.Abs(p.x),Mathf.Abs(p.z)),wall-1e-3f,"出っ張りは外装の壁の外側（壁の面に埋まらない）");
                    Assert.LessOrEqual(Mathf.Max(Mathf.Abs(p.x),Mathf.Abs(p.z)),wall+AsteriaKitFacade.LedgeProtrusion+1e-3f,"張り出しは LedgeProtrusion まで");
                    float nearest=Mathf.Round(p.y/AsteriaKitFacade.FloorMeters)*AsteriaKitFacade.FloorMeters;
                    Assert.LessOrEqual(Mathf.Abs(p.y-nearest),AsteriaKitFacade.LedgeHeight*0.5f+1e-3f,"出っ張りの高さは床の境の上下 LedgeHeight/2 の中");
                    Assert.That(nearest,Is.InRange(4f,96f),"地面（0 m）と屋上（100 m）の境には作らない");
                }
                Assert.AreEqual(24*4*3*2,Triangles(mesh),"床の境 24 × 4 辺 × 3 面（外面・上面・下面）× 2 三角形（20 m の辺は MaxEdge 以下で分割されない）");
                foreach(Vector2 uv in mesh.uv){
                    Vector2 range=AsteriaKitFacade.VRange((int)AsteriaKitFacade.Band.Trim);
                    Assert.That(uv.y,Is.InRange(range.x-1e-5f,range.y+1e-5f),"出っ張りは帯 Trim の中だけ");
                }
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void NearDetailOnlyBuildsTheFloorsInsideTheHeightWindow(){
            Mesh full=Near(Style,20f,20f,100f,0f,100f);
            Mesh window=Near(Style,20f,20f,100f,40f,60f);
            Mesh empty=Near(Style,20f,20f,100f,60f,60f);
            Mesh below=Near(Style,20f,20f,100f,-50f,-10f);
            Mesh above=Near(Style,20f,20f,100f,200f,260f);
            try{
                Assert.AreEqual(6*4*3*2,Triangles(window),"40〜60 m の床の境は 40・44・48・52・56・60 の 6 か所");
                Assert.Less(window.bounds.min.y,60f);
                Assert.GreaterOrEqual(window.bounds.min.y,40f-AsteriaKitFacade.LedgeHeight);
                Assert.LessOrEqual(window.bounds.max.y,60f+AsteriaKitFacade.LedgeHeight);
                Assert.Greater(Triangles(full),Triangles(window));
                Assert.AreEqual(0,Triangles(empty),"高さの範囲が空なら何も作らない");
                Assert.AreEqual(0,Triangles(below),"箱の下の範囲は何も作らない");
                Assert.AreEqual(0,Triangles(above),"箱の上の範囲は何も作らない");
            }finally{
                UnityEngine.Object.DestroyImmediate(full);UnityEngine.Object.DestroyImmediate(window);UnityEngine.Object.DestroyImmediate(empty);
                UnityEngine.Object.DestroyImmediate(below);UnityEngine.Object.DestroyImmediate(above);
            }
        }

        [Test]
        public void FinsAreOnlyAddedWhenTheWallBandIsFinsAndStayInsideTheirBandAndWindow(){
            Mesh plain=Near(Style,20f,20f,100f,40f,60f);
            Mesh fins=Near(FinStyle,20f,20f,100f,40f,60f);
            try{
                int finTriangles=Triangles(fins)-Triangles(plain);
                Assert.AreEqual(4*10*3*2,finTriangles,"辺ごとに 2 m おき（20 m で 10 本）× 3 面（外面・両側面）× 2 三角形");
                float limit=10f+AsteriaKitFacade.WallOutset+AsteriaKitFacade.FinProtrusion;
                foreach(Vector3 p in fins.vertices){
                    Assert.LessOrEqual(Mathf.Max(Mathf.Abs(p.x),Mathf.Abs(p.z)),limit+1e-3f,"フィンの張り出しは FinProtrusion まで");
                    Assert.That(p.y,Is.InRange(40f-AsteriaKitFacade.LedgeHeight,60f+AsteriaKitFacade.LedgeHeight),"フィンも高さの範囲の中だけ");
                }
                foreach(Vector2 uv in fins.uv){
                    Assert.That(uv.y,Is.InRange(0f,1f));
                    int band=Mathf.FloorToInt(uv.y*8f);
                    Vector2 range=AsteriaKitFacade.VRange(band);
                    Assert.That(uv.y,Is.InRange(range.x-1e-5f,range.y+1e-5f),"フィンの v は帯の余白の内側");
                }
            }finally{UnityEngine.Object.DestroyImmediate(plain);UnityEngine.Object.DestroyImmediate(fins);}
        }

        [Test]
        public void NearDetailIsDeterministicAndRejectsBadInput(){
            Mesh a=Near(FinStyle,40f,30f,64f,0f,64f,9L);
            Mesh b=Near(FinStyle,40f,30f,64f,0f,64f,9L);
            try{
                CollectionAssert.AreEqual(a.vertices,b.vertices);
                CollectionAssert.AreEqual(a.uv,b.uv);
            }finally{UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);}
            var (bottom,top)=Box(10f,10f,20f);
            Assert.Throws<ArgumentNullException>(()=>AsteriaKitFacade.AddNearDetail(null,bottom,top,true,1L,Style,0f,20f));
            Assert.Throws<ArgumentException>(()=>AsteriaKitFacade.AddNearDetail(new AsteriaMeshKit(),new Vector3[3],top,true,1L,Style,0f,20f));
        }

        [Test]
        public void ARealTileNearDetailOnlyDressesBuildingsAroundTheViewerAndStaysInsideTheWindow(){
            AsteriaCityModel model=Model();
            AsteriaKitCatalog catalog=SyntheticCatalog(4);
            try{
                Assert.IsTrue(model.TryNearestBuildingTile(model.Environment.Hero.X,model.Environment.Hero.Y,AsteriaCity.DetailMinimumBuildings,out int ix,out int iy));
                AsteriaCityModel.TileShellBuilder shell=model.BeginTileShell(ix,iy,catalog);
                DestroyAll(BuildChunks(shell,double.PositiveInfinity,out _));
                // 視点: 区画の中心の地面から 40 m 上。範囲: 水平 180 m・高さ上下 60 m
                var eye=new Vector3(0f,40f,0f);
                AsteriaCityModel.TileShellBuilder near=model.BeginTileNear(ix,iy,catalog,eye,AsteriaCity.NearRadius,AsteriaCity.NearHalfWindow);
                List<Mesh> chunks=BuildChunks(near,double.PositiveInfinity,out _);
                try{
                    int triangles=0;
                    foreach(Mesh m in chunks){
                        triangles+=Triangles(m);
                        foreach(Vector3 p in m.vertices){Assert.IsFalse(float.IsNaN(p.x)||float.IsNaN(p.y)||float.IsNaN(p.z));}
                        foreach(Vector2 uv in m.uv){Assert.That(uv.y,Is.InRange(0f,1f));}
                    }
                    Assert.Greater(triangles,0,"視点の近くには建物がある");
                    Assert.Less(near.Dressed,shell.Dressed,"範囲の外の建物は作らない（区画の建物の一部だけ）");
                }finally{DestroyAll(chunks);}
                // 視点が区画のはるか上空・はるか遠くなら何も作らない
                foreach(Vector3 far in new[]{new Vector3(0f,5000f,0f),new Vector3(100000f,40f,0f)}){
                    AsteriaCityModel.TileShellBuilder none=model.BeginTileNear(ix,iy,catalog,far,AsteriaCity.NearRadius,AsteriaCity.NearHalfWindow);
                    List<Mesh> empty=BuildChunks(none,double.PositiveInfinity,out _);
                    try{
                        int sum=0;foreach(Mesh m in empty){sum+=Triangles(m);}
                        Assert.AreEqual(0,sum,"範囲が建物に届かなければ三角形は 0");
                    }finally{DestroyAll(empty);}
                }
            }finally{UnityEngine.Object.DestroyImmediate(catalog);}
        }
    }
}
