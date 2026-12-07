using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 夜の通りの配置（AsteriaStreetLayout）と層のメッシュの作成（AsteriaStreetLayerBuild）の契約（計画書 DevelopmentDocs/Plans/AsteriaNightStreet.md「E4 の設計」の 8 と 6）。
    /// 純粋な配置（Unity のオブジェクトを作らない）と、実行時のメッシュ（DontSave）の頂点・辺・三角形の数。
    /// </summary>
    public sealed class AsteriaStreetLayoutTests{
        private const string CatalogPath="Assets/Developer/Prototypes/Asteria/Kit/AsteriaKitCatalog.asset";

        private static AsteriaKitCatalog Catalog(){
            var catalog=AssetDatabase.LoadAssetAtPath<AsteriaKitCatalog>(CatalogPath);
            Assert.IsNotNull(catalog,"都市キットのカタログ "+CatalogPath);
            return catalog;
        }

        private static string Summary(AsteriaStreetLayout layout){
            var b=new System.Text.StringBuilder();
            foreach(AsteriaStreetBuilding x in layout.Buildings){b.Append(FormattableString.Invariant($"{x.Side},{x.Type},{x.S0:0.###},{x.S1:0.###},{x.Depth},{x.Height},{x.Key};"));}
            foreach(AsteriaStreetLine l in layout.Lines){b.Append(FormattableString.Invariant($"{l.A.x:0.###},{l.A.y:0.###},{l.A.z:0.###},{l.B.x:0.###},{l.B.y:0.###},{l.B.z:0.###},{l.Kind},{l.Light};"));}
            return b.ToString();
        }

        /// <summary>同じ入力から同じ配置（建物・線）。建物は両側で s = −12〜640 m を隙間・重なりなく埋め、型はカタログに有る。</summary>
        [Test]
        public void LayoutIsDeterministicAndFillsBothSides(){
            AsteriaKitCatalog catalog=Catalog();
            var a=new AsteriaStreetLayout(catalog);var b=new AsteriaStreetLayout(catalog);
            Assert.AreEqual(Summary(a),Summary(b),"同じ配置");
            foreach(int side in new[]{-1,1}){
                float s=AsteriaStreetLayout.BuildingStart;
                int count=0;
                foreach(AsteriaStreetBuilding x in a.Buildings){
                    if(x.Side!=side){continue;}
                    Assert.That(x.S0,Is.EqualTo(s).Within(1e-4f),"隙間・重なりが無い（"+side+" の "+count+" 棟目）");
                    Assert.That(x.S1-x.S0,Is.GreaterThanOrEqualTo(16f),"短すぎる建物が無い");
                    Assert.That(x.Height,Is.GreaterThanOrEqualTo(36f),"排熱塔（z = 26〜33 m）が載る高さ");
                    Assert.IsNotNull(catalog.Find(x.Type),"型 "+x.Type+" がカタログに有る");
                    s=x.S1;count++;
                }
                Assert.That(s,Is.EqualTo(AsteriaStreetLayout.BuildingEnd).Within(1e-4f),"640 m で終わる");
                Assert.That(count,Is.GreaterThan(8));
            }
            new List<AsteriaStreetItem>(a.Items(AsteriaStreetLayer.Facade));
            Assert.AreEqual(0,a.FacadeSkipped,"すべての建物に外装を敷ける");
            var none=new AsteriaStreetLayout(null);
            Assert.AreEqual(0,none.Items(AsteriaStreetLayer.Facade).Count,"カタログが無ければ外装は敷かない（Fail Closed）");
            Assert.AreEqual(none.Buildings.Count,none.FacadeSkipped);
        }

        /// <summary>
        /// 外接直方体は名所の塔の空地（塔の中心から 1,500 m）の中にあり、塔の底面（北面 s = −26 m）より北。床は O で地面 + 0.05 m の接平面なので、
        /// 球面からの浮きは両端でも 0.05〜0.1 m（地形より下にならない）。
        /// </summary>
        [Test]
        public void BoundsStayInsideTheClearanceAndNorthOfTheTower(){
            var layout=new AsteriaStreetLayout(Catalog());
            AsteriaWorld world=AsteriaWorld.Parse(System.IO.File.ReadAllText(AsteriaWorld.AssetPath));
            double north=AsteriaLandmarkModel.PadNorthOffset(world);
            Bounds bounds=layout.LocalBounds;
            Assert.That(bounds.min.z,Is.GreaterThanOrEqualTo(-26f-1e-3f),"塔の北面（塔の中心から北 200 m = O から −26 m）より北");
            foreach(float x in new[]{bounds.min.x,bounds.max.x}){
                foreach(float s in new[]{bounds.min.z,bounds.max.z}){
                    double fromTower=Math.Sqrt(x*(double)x+(s+north)*(s+north));
                    Assert.That(fromTower,Is.LessThan(1500-500),"塔の中心から 1,500 m の空地の中（500 m の余裕）");
                }
            }
            double r=world.PlanetRadius+300.0;
            foreach(float s in new[]{AsteriaStreetLayout.FloorStart,AsteriaStreetLayout.FloorEnd}){
                double lift=AsteriaStreetFrame.FloorLift+s*(double)s/(2*r);
                Assert.That(lift,Is.InRange(0.05,0.1),"s = "+s+" m の床の地面からの高さ");
            }
            foreach(AsteriaStreetBuilding b in layout.Buildings){
                Assert.That(Math.Abs(b.NearX),Is.EqualTo(AsteriaStreetLayout.WallX+AsteriaKitFacade.WallOutset).Within(1e-5),"箱の面は外装の面（12.5 m）の 0.4 m 奥");
                Assert.That(Math.Abs(b.NearX),Is.LessThan(AsteriaStreetLayout.FloorHalfWidth),"床は箱の足元の下まで（隙間が無い）");
            }
        }

        /// <summary>
        /// 線光源は見える発光の帯と同じ値から作る: 床の帯は線光源の中心から半径だけ下（床の上 1 cm 浮かせた面）、角柱の帯は線光源の中心線そのもの。
        /// 帯の幅は 2 × 半径、長さは線分の長さ。アーチの下面の線は発光だけ（線光源にしない）。
        /// </summary>
        [Test]
        public void LightLinesMatchTheVisibleBands(){
            var layout=new AsteriaStreetLayout(Catalog());
            int flat=0,box=0,archGlow=0;
            var kinds=new HashSet<AsteriaLineLightKind>();
            foreach(AsteriaStreetLine l in layout.Lines){
                if(!l.Light){archGlow++;Assert.AreEqual(AsteriaStreetLayer.Structure,l.Layer,"発光だけの線はアーチの下面");continue;}
                kinds.Add(l.Kind);
                var b=new AsteriaStreetMeshBuilder();
                AsteriaStreetLayout.EmitLine(b,l);
                Mesh mesh=b.ToMesh("test");
                try{
                    Vector3[] v=mesh.vertices;
                    Vector3 center=Vector3.zero;foreach(Vector3 p in v){center+=p;}center/=v.Length;
                    Vector3 lightCenter=(l.LightA+l.LightB)*0.5f;
                    if(l.Flat){
                        Assert.That(Vector3.Distance(center+l.Normal*(l.Radius-0.01f),lightCenter),Is.LessThan(1e-3f),"床の帯の中心 + (半径 − 1 cm) = 線光源の中心");
                        flat++;
                    }else{
                        Assert.That(Vector3.Distance(center,lightCenter),Is.LessThan(1e-3f),"角柱の帯の中心 = 線光源の中心");
                        box++;
                    }
                    Bounds mb=mesh.bounds;
                    Assert.That(Mathf.Max(mb.size.x,Mathf.Max(mb.size.y,mb.size.z)),Is.EqualTo(Vector3.Distance(l.A,l.B)).Within(2.5f*l.Radius+1e-3f),"帯の長さ");
                    var uv1=new List<Vector2>();mesh.GetUVs(1,uv1);
                    var uv2=new List<Vector4>();mesh.GetUVs(2,uv2);
                    for(int i=0;i<uv1.Count;i++){
                        Assert.AreEqual(1f,uv1[i].y,"発光の Tag");
                        Assert.That(Vector3.Distance(uv2[i],l.Radiance),Is.LessThan(1e-4f),"発光の放射輝度 = 線光源の放射輝度");
                    }
                }finally{UnityEngine.Object.DestroyImmediate(mesh);}
            }
            Assert.That(flat,Is.GreaterThan(100));Assert.That(box,Is.GreaterThan(100));
            Assert.AreEqual(14*AsteriaStreetLayout.BayCount,archGlow,"アーチ 1 本に 14 分割の発光の帯");
            CollectionAssert.IsSupersetOf(kinds,new[]{AsteriaLineLightKind.FloorGuide,AsteriaLineLightKind.FloorEdge,AsteriaLineLightKind.FloorDash,AsteriaLineLightKind.WallPipe,AsteriaLineLightKind.CatwalkEdge,AsteriaLineLightKind.Structure});
        }

        /// <summary>
        /// 層のメッシュ（全段）: チャンクの頂点は 8,192 以下、三角形の辺は分割の上限（床 2 m・ほか 8 m）の対角以下、三角形の数を記録する（予算は計画書の 100 m あたりの上限に対する比で報告）。
        /// 実行時のメッシュは保存しない（DontSave）。
        /// </summary>
        [Test]
        public void LayerMeshesStayWithinChunkAndEdgeLimits(){
            var layout=new AsteriaStreetLayout(Catalog());
            var perTier=new int[AsteriaStreetLayout.TierCount];
            var report=new System.Text.StringBuilder();
            foreach(AsteriaStreetLayer layer in Enum.GetValues(typeof(AsteriaStreetLayer))){
                var build=new AsteriaStreetLayerBuild(layer,layout.Items(layer));
                try{
                    build.Complete();
                    Assert.IsTrue(build.Done);
                    Assert.That(build.Chunks.Count,Is.GreaterThan(0),layer+" のメッシュ");
                    Assert.That(build.MaxChunkVertexCount,Is.LessThanOrEqualTo(AsteriaStreetLayerBuild.MaxChunkVertices),layer+" のチャンクの頂点");
                    float limit=(layer==AsteriaStreetLayer.Floor?AsteriaStreetLayout.FloorCell:AsteriaStreetLayout.BoxEdge)*Mathf.Sqrt(2f)+1e-3f;
                    Assert.That(build.LongestEdge,Is.LessThanOrEqualTo(limit),layer+" の三角形の辺");
                    foreach(Mesh m in build.Chunks){Assert.AreEqual(HideFlags.DontSave,m.hideFlags&HideFlags.DontSave,"実行時のメッシュは保存しない");}
                    perTier[AsteriaStreetLayout.TierOf(layer)]+=build.Triangles;
                    report.Append(FormattableString.Invariant($"{layer}={build.Triangles} chunks={build.Chunks.Count} maxVerts={build.MaxChunkVertexCount}; "));
                }finally{build.Discard();}
            }
            float hundreds=(AsteriaStreetLayout.FloorEnd-AsteriaStreetLayout.FloorStart)/100f;
            TestContext.WriteLine(report+FormattableString.Invariant($"tier0={perTier[0]} ({perTier[0]/hundreds:0}/100m) tier1+={perTier[1]} ({perTier[1]/hundreds:0}/100m) tier2+={perTier[2]} ({perTier[2]/hundreds:0}/100m)"));
            Assert.That(perTier[0],Is.GreaterThan(0));
        }

        /// <summary>
        /// 段 0 の建物の箱の色は、建物の外装（段 1）と同じ様式の壁の帯・屋根の帯（頂点の UV2.xy。Tag = −2）。様式が分からない（カタログが無い）箱は (−1, −1)（シート全体の平均）。
        /// 以前はシート全体の平均 1 色（倍率 0.2 を 1 視点で較正）で、屋根の帯が広く見える遠景で段 1 と色・明るさが合わず、下がる境で通りの輝度が 2.1 倍に跳んだ。
        /// </summary>
        [Test]
        public void BoxColourFollowsTheFacadeStyleOfEachBuilding(){
            AsteriaKitCatalog catalog=Catalog();
            var layout=new AsteriaStreetLayout(catalog);
            var expected=new System.Collections.Generic.HashSet<(int,int)>();
            foreach(AsteriaStreetBuilding b in layout.Buildings){
                Assert.IsTrue(catalog.TryResolve(b.Type,b.Key,out AsteriaKitCatalog.Variant v),"建物 "+b.Type+" の様式");
                expected.Add((v.Style.Wall,v.Style.Roof));
            }
            Assert.That(expected.Count,Is.GreaterThan(1),"建物ごとに様式が違う（1 色の平均では済まない）");
            Assert.That(CollectBoxBands(layout),Is.EquivalentTo(expected));
            Assert.That(CollectBoxBands(new AsteriaStreetLayout(null)),Is.EquivalentTo(new[]{(-1,-1)}),"様式が分からなければシート全体の平均");
            Assert.That(AsteriaStreetSurface.TrimAverageOf(3,5).Extra,Is.EqualTo(new Vector4(3,5,0,0)));
            Assert.That(AsteriaStreetSurface.TrimAverageOf(-1,5).Extra,Is.EqualTo(new Vector4(-1,-1,0,0)),"片方でも不明ならシート全体");
        }

        private static System.Collections.Generic.HashSet<(int,int)> CollectBoxBands(AsteriaStreetLayout layout){
            var build=new AsteriaStreetLayerBuild(AsteriaStreetLayer.Boxes,layout.Items(AsteriaStreetLayer.Boxes));
            var found=new System.Collections.Generic.HashSet<(int,int)>();
            try{
                build.Complete();
                var parts=new System.Collections.Generic.List<Vector2>();var extras=new System.Collections.Generic.List<Vector4>();
                foreach(Mesh m in build.Chunks){
                    m.GetUVs(1,parts);m.GetUVs(2,extras);
                    for(int i=0;i<parts.Count;i++){
                        if(parts[i].y==-2f){found.Add(((int)extras[i].x,(int)extras[i].y));}
                    }
                }
            }finally{build.Discard();}
            return found;
        }

        /// <summary>
        /// 予算に収まらない作業は始めない: 予算 0 では、フレームの最初の作業（項目 1 つかメッシュ化 1 つ）だけを進め、同じフレームの 2 回目以降の Step は何もしない
        /// （1 フレームの作成量を「予算、または作業 1 つ」に抑える。計画書 E4 の設計の 4）。フレームを替えれば次の 1 つへ進み、最後まで作り終える。
        /// </summary>
        [Test]
        public void StepStartsOnlyWorkThatFitsTheBudgetButAlwaysAdvancesOncePerFrame(){
            var layout=new AsteriaStreetLayout(null);
            var build=new AsteriaStreetLayerBuild(AsteriaStreetLayer.Machines,layout.Items(AsteriaStreetLayer.Machines));
            var spent=new AsteriaStreetBudget(0);
            try{
                int frames=0;
                while(!build.Done&&frames<10000){
                    spent.BeginFrame();
                    int before=build.ItemsDone,chunks=build.Chunks.Count;
                    build.Step(spent);
                    Assert.That((build.ItemsDone-before)+(build.Chunks.Count-chunks),Is.LessThanOrEqualTo(1),"フレーム "+frames+" は作業 1 つまで");
                    int after=build.ItemsDone+build.Chunks.Count;
                    build.Step(spent);
                    Assert.AreEqual(after,build.ItemsDone+build.Chunks.Count,"同じフレームの 2 回目の Step は予算 0 では何もしない");
                    frames++;
                }
                Assert.IsTrue(build.Done,"フレームを重ねれば作り終える");
                Assert.That(frames,Is.EqualTo(build.ItemCount+build.Chunks.Count).Within(1),"1 フレーム 1 作業（項目とメッシュ化。最後のフレームは完了の判定だけのことがある）");
                Assert.That(build.MaxItemMilliseconds,Is.GreaterThan(0));
                var unlimited=new AsteriaStreetBudget(1e9);
                unlimited.BeginFrame();
                build.Discard();
                build.Step(unlimited);
                Assert.That(build.ItemsDone,Is.GreaterThan(1),"予算に余裕があれば 1 フレームに複数の項目");
            }finally{build.Discard();}
            Assert.AreEqual(0,build.ItemsDone,"Discard で最初から");
        }
    }
}
