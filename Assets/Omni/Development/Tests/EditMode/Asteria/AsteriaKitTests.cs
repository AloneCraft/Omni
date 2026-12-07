using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Asteria.Editor;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 容量ティア（AsteriaQualityBudget）の契約: 上限・採用範囲の表、引数の読み取り、ティアを替えても建物の配置と「どのマスター変種か」が変わらないこと。
    /// DevelopmentDocs/Plans/AsteriaBlenderKit.md「容量ティア」。
    /// </summary>
    public sealed class AsteriaQualityBudgetTests{
        [Test]
        public void TierTableMatchesTheDocument(){
            Assert.AreEqual(200L*1024*1024,AsteriaQualityBudget.Web.LimitBytes,"web は従来の固定 200 MB と同じ");
            Assert.AreEqual(1024L*1024*1024,AsteriaQualityBudget.OneGigabyte.LimitBytes);
            Assert.AreEqual(2048L*1024*1024,AsteriaQualityBudget.TwoGigabytes.LimitBytes);
            Assert.AreEqual(new[]{1024,2048,4096},AsteriaQualityBudget.Tiers.Select(t=>t.TextureMaxSize).ToArray());
            Assert.AreEqual(new[]{1,0,0},AsteriaQualityBudget.Tiers.Select(t=>t.FirstLod).ToArray());
            Assert.AreEqual(new[]{2,3,4},AsteriaQualityBudget.Tiers.Select(t=>t.VariantsPerType).ToArray());
            for(int i=1;i<AsteriaQualityBudget.Tiers.Count;i++){
                Assert.Greater(AsteriaQualityBudget.Tiers[i].LimitBytes,AsteriaQualityBudget.Tiers[i-1].LimitBytes,"上限は昇順");
                Assert.GreaterOrEqual(AsteriaQualityBudget.Tiers[i].TextureMaxSize,AsteriaQualityBudget.Tiers[i-1].TextureMaxSize);
                Assert.LessOrEqual(AsteriaQualityBudget.Tiers[i].FirstLod,AsteriaQualityBudget.Tiers[i-1].FirstLod);
                Assert.GreaterOrEqual(AsteriaQualityBudget.Tiers[i].VariantsPerType,AsteriaQualityBudget.Tiers[i-1].VariantsPerType);
            }
            foreach(AsteriaQualityBudget tier in AsteriaQualityBudget.Tiers){Assert.Less(tier.TargetBytes,tier.LimitBytes,tier.Id);}
        }

        [TestCase("web",200)]
        [TestCase("WEB",200)]
        [TestCase(" 1gb ",1024)]
        [TestCase("2GB",2048)]
        [TestCase("350mb",350)]
        [TestCase("1.5gb",1536)]
        [TestCase("64mb",64)]
        public void ParsesTiers(string text,long megabytes){
            Assert.IsTrue(AsteriaQualityBudget.TryParse(text,out AsteriaQualityBudget budget),text);
            Assert.AreEqual(megabytes*1024*1024,budget.LimitBytes);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("big")]
        [TestCase("0mb")]
        [TestCase("-5gb")]
        [TestCase("mb")]
        [TestCase("12")]
        [TestCase("nanmb")]
        public void RejectsUnreadableTiers(string text){
            Assert.IsFalse(AsteriaQualityBudget.TryParse(text,out AsteriaQualityBudget budget),text);
            Assert.IsNull(budget);
            Assert.Throws<FormatException>(()=>AsteriaQualityBudget.Parse(text??""));
        }

        [Test]
        public void CustomLimitUsesTheLargestTierThatFits(){
            Assert.AreEqual(AsteriaQualityBudget.Web.TextureMaxSize,AsteriaQualityBudget.ForLimit(64L*1024*1024).TextureMaxSize,"web に収まらない小さな上限は web の採用範囲");
            Assert.AreEqual(AsteriaQualityBudget.Web.VariantsPerType,AsteriaQualityBudget.ForLimit(500L*1024*1024).VariantsPerType);
            Assert.AreEqual(AsteriaQualityBudget.OneGigabyte.TextureMaxSize,AsteriaQualityBudget.ForLimit(1500L*1024*1024).TextureMaxSize);
            Assert.AreEqual(AsteriaQualityBudget.TwoGigabytes.TextureMaxSize,AsteriaQualityBudget.ForLimit(4096L*1024*1024).TextureMaxSize);
            Assert.AreEqual(250L*1024*1024,AsteriaQualityBudget.ForLimit(500L*1024*1024).TargetBytes,"目標は上限の半分");
        }

        [Test]
        public void CommandLineTierDefaultsToWebAndRefusesBadValues(){
            Assert.AreSame(AsteriaQualityBudget.Web,AsteriaWebGpuBuilder.ReadTier(new[]{"Unity.exe","-batchmode"}));
            Assert.AreSame(AsteriaQualityBudget.OneGigabyte,AsteriaWebGpuBuilder.ReadTier(new[]{"Unity.exe","-asteriaTier","1gb","-batchmode"}));
            Assert.Throws<FormatException>(()=>AsteriaWebGpuBuilder.ReadTier(new[]{"Unity.exe","-asteriaTier","huge"}),"読めない値を既定へ落とさない");
            Assert.Throws<ArgumentException>(()=>AsteriaWebGpuBuilder.ReadTier(new[]{"Unity.exe","-asteriaTier"}));
        }

        [Test]
        public void MasterVariantDependsOnlyOnTheBuildingKey(){
            var seen=new HashSet<int>();
            for(uint key=1;key<=2000;key++){
                int master=AsteriaQualityBudget.MasterVariant(key,4);
                Assert.That(master,Is.InRange(0,3));
                Assert.AreEqual(master,AsteriaQualityBudget.MasterVariant(key,4),"同じ鍵は同じ番号");
                seen.Add(master);
            }
            Assert.AreEqual(4,seen.Count,"4 変種がすべて選ばれる（偏りの確認）");
        }

        [Test]
        public void TiersChangeOnlyTheSlotMappingNotTheLayoutOrMasterChoice(){
            var building=new CityBuilding{Key=12345,Type="tower",X=100,Y=-40,Theta=30,W=26,D=24,H=120,HasPodium=true,PodiumW=44,PodiumD=40,PodiumH=20};
            string Layout(){
                var boxes=new List<CityBox>();
                AsteriaCityGrammar.Parts(building,boxes);
                return string.Join(";",boxes.Select(b=>string.Join(",",b.X,b.Y,b.Theta,b.W,b.D,b.Z0,b.Z1)));
            }
            string before=Layout();
            int baseline=-1;
            foreach(AsteriaQualityBudget tier in AsteriaQualityBudget.Tiers){
                int master=AsteriaQualityBudget.MasterVariant(building.Key,4);
                if(baseline<0){baseline=master;}
                Assert.AreEqual(baseline,master,"マスター番号はティアに依らない: "+tier.Id);
                int slot=tier.SlotFor(master,4);
                Assert.That(slot,Is.InRange(0,tier.AdoptedVariants(4)-1),tier.Id);
                Assert.AreEqual(before,Layout(),"ティア "+tier.Id+" を引いても配置は変わらない");
            }
        }

        [Test]
        public void SlotMappingIsAPrefixOfTheMasterVariants(){
            foreach(AsteriaQualityBudget tier in AsteriaQualityBudget.Tiers){
                int adopted=tier.AdoptedVariants(4);
                for(int master=0;master<4;master++){
                    int slot=tier.SlotFor(master,4);
                    Assert.AreEqual(master%adopted,slot,tier.Id);
                    if(master<adopted){Assert.AreEqual(master,slot,"採用した変種はそのまま使う: "+tier.Id);}
                }
            }
            Assert.AreEqual(2,AsteriaQualityBudget.Web.AdoptedVariants(10),"上限は VariantsPerType");
            Assert.AreEqual(1,AsteriaQualityBudget.Web.AdoptedVariants(1),"マスターが少なければそれだけ");
        }

        [Test]
        public void LodAdoptionFollowsFirstLod(){
            Assert.IsFalse(AsteriaQualityBudget.Web.AdoptsLod(0));
            Assert.IsTrue(AsteriaQualityBudget.Web.AdoptsLod(1));
            Assert.IsTrue(AsteriaQualityBudget.Web.AdoptsLod(2));
            Assert.IsFalse(AsteriaQualityBudget.Web.AdoptsLod(3));
            Assert.IsTrue(AsteriaQualityBudget.TwoGigabytes.AdoptsLod(0));
        }
    }

    /// <summary>ビルドの容量の分類と build-report.json（AsteriaBuildReport）。ビルドせずに検証できる純関数。</summary>
    public sealed class AsteriaBuildReportTests{
        [Serializable] private sealed class Row{public string name;public long bytes;}
        [Serializable] private sealed class TierInfo{public string id;public long limitBytes;public int textureMaxSize;}
        [Serializable] private sealed class PagesInfo{public bool applies;public long totalBytes;public long repositoryBudgetBytes;public float repositoryRatio;public string largestFile;public long largestFileBytes;public long fileLimitBytes;public bool fileWarning;public bool ok;}
        [Serializable] private sealed class KitInfo{public long bytes;public List<Row> categories;}
        [Serializable] private sealed class Report{public string target;public TierInfo tier;public long outputBytes;public long limitBytes;public bool withinBudget;public PagesInfo pages;public List<Row> categories;public KitInfo kit;public List<Row> outputFiles;public List<Row> types;public List<Row> assets;}

        private static readonly List<(string source,string typeName,ulong bytes)> Packed=new List<(string,string,ulong)>{
            ("Assets/A/tex.png","Texture2D",4000),("Assets/A/cube.exr","Cubemap",1000),("Assets/A/m.fbx","Mesh",300),("Assets/A/s.wav","AudioClip",700),
            ("Assets/A/s.shader","Shader",50),("Assets/A/m.mat","Material",20),("Assets/A/Kit/Textures/t.png","Texture2D",900),("Assets/A/Kit/Models/k.fbx","Mesh",80),
            ("Assets/A/x.cs","MonoScript",11),
        };

        [TestCase("Texture2D","texture")][TestCase("Cubemap","texture")][TestCase("RenderTexture","texture")][TestCase("Mesh","mesh")]
        [TestCase("AudioClip","audio")][TestCase("Shader","shader")][TestCase("ComputeShader","shader")][TestCase("Material","material")]
        [TestCase("AnimationClip","animation")][TestCase("MonoScript","other")][TestCase("(不明)","other")]
        public void ClassifiesUnityTypes(string typeName,string category){
            Assert.AreEqual(category,AsteriaBuildReport.Classify(typeName));
        }

        [Test]
        public void SumByCategoryKeepsEveryCategoryAndTheTotal(){
            Dictionary<string,ulong> sums=AsteriaBuildReport.SumByCategory(Packed.Select(p=>(p.typeName,p.bytes)));
            CollectionAssert.AreEquivalent(AsteriaBuildReport.Categories,sums.Keys);
            Assert.AreEqual(5900UL,sums[AsteriaBuildReport.Texture]);
            Assert.AreEqual(380UL,sums[AsteriaBuildReport.Mesh]);
            Assert.AreEqual(0UL,sums[AsteriaBuildReport.Animation],"無い分類も 0 で出す");
            Assert.AreEqual(Packed.Aggregate(0UL,(a,p)=>a+p.bytes),sums.Values.Aggregate(0UL,(a,v)=>a+v),"分類の合計 = 全体");
        }

        [Test]
        public void LimitIsExclusiveLikeTheOldFixedCheck(){
            AsteriaQualityBudget web=AsteriaQualityBudget.Web;
            Assert.IsFalse(AsteriaBuildReport.IsOverLimit(web.LimitBytes-1,web));
            Assert.IsTrue(AsteriaBuildReport.IsOverLimit(web.LimitBytes,web),"200 MB 未満にする（従来の total>=limit で失敗）");
            Assert.IsTrue(AsteriaBuildReport.IsOverTarget(web.TargetBytes,web));
            Assert.IsFalse(AsteriaBuildReport.IsOverTarget(web.TargetBytes-1,web));
        }

        [Test]
        public void ReportIsValidJsonWithTierCategoriesAndKitBreakdown(){
            var files=new List<(string,long)>{("a/Build/x.wasm.br",900),("a/Build/x.data.br",300),("a/index.html",5),("a/Build/x.framework.js.br",95)};
            string json=AsteriaBuildReport.Describe("WebGL",1300,AsteriaQualityBudget.Web,Packed,files,"Assets/A/Kit/");
            Report report=JsonUtility.FromJson<Report>(json);
            Assert.AreEqual("WebGL",report.target);
            Assert.AreEqual("web",report.tier.id);
            Assert.AreEqual(1024,report.tier.textureMaxSize);
            Assert.AreEqual(1300,report.outputBytes);
            Assert.IsTrue(report.withinBudget);
            Assert.AreEqual(AsteriaBuildReport.Categories.Length,report.categories.Count);
            Assert.AreEqual(980,report.kit.bytes,"キット以下の合計");
            Assert.AreEqual(900,report.kit.categories.Single(c=>c.name=="texture").bytes);
            Assert.AreEqual(80,report.kit.categories.Single(c=>c.name=="mesh").bytes);
            Assert.AreEqual(".br",report.outputFiles[0].name,"拡張子ごとの合計は大きい順");
            Assert.AreEqual(1295,report.outputFiles[0].bytes);
            Assert.AreEqual(9,report.assets.Count);
            string over=AsteriaBuildReport.Describe("WebGL",AsteriaQualityBudget.Web.LimitBytes,AsteriaQualityBudget.Web,Packed,files,null);
            Assert.IsFalse(JsonUtility.FromJson<Report>(over).withinBudget,"予算超過は withinBudget=false");
        }

        /// <summary>GitHub Pages へ公開するティア（web・1gb）は、合計が 1 GB 未満・最大のファイルが 100 MB 未満でなければならない。2gb はローカル確認用で対象外。</summary>
        [Test]
        public void PagesCheckAppliesToThePublishedTiersOnly(){
            Assert.IsTrue(AsteriaQualityBudget.Web.Publishable);
            Assert.IsTrue(AsteriaQualityBudget.OneGigabyte.Publishable);
            Assert.IsFalse(AsteriaQualityBudget.TwoGigabytes.Publishable);
            Assert.IsTrue(AsteriaQualityBudget.ForLimit(350L*1024*1024).Publishable);
            Assert.IsFalse(AsteriaQualityBudget.ForLimit(1500L*1024*1024).Publishable,"1 GB を超える上限のティアは公開しない");
            const long MiB=1024*1024;
            var ok=new List<(string,long)>{("a/Build/x.data.unityweb",99*MiB),("a/index.html",5)};
            Assert.IsFalse(AsteriaBuildReport.EvaluatePages(ok,AsteriaQualityBudget.OneGigabyte).Violated);
            var big=new List<(string,long)>{("a/Build/x.data.unityweb",100*MiB),("a/index.html",5)};
            AsteriaBuildReport.PagesCheck bigCheck=AsteriaBuildReport.EvaluatePages(big,AsteriaQualityBudget.Web);
            Assert.IsTrue(bigCheck.Violated,"最大のファイルが 100 MB 以上");
            Assert.IsFalse(AsteriaBuildReport.EvaluatePages(big,AsteriaQualityBudget.TwoGigabytes).Violated,"2gb は検査の対象外");
            Assert.AreEqual("a/Build/x.data.unityweb",bigCheck.LargestName);
            var many=new List<(string,long)>();
            for(int i=0;i<11;i++){many.Add(("f"+i,99*MiB));}
            Assert.IsTrue(AsteriaBuildReport.EvaluatePages(many,AsteriaQualityBudget.OneGigabyte).Violated,"合計が 1 GB 以上（1,089 MB）");
            Assert.IsTrue(AsteriaBuildReport.EvaluatePages(new List<(string,long)>{("a",80*MiB)},AsteriaQualityBudget.Web).FileWarning,"80 MB 以上は警告");
            Assert.IsFalse(AsteriaBuildReport.EvaluatePages(new List<(string,long)>{("a",79*MiB)},AsteriaQualityBudget.Web).FileWarning);
        }

        [Test]
        public void ReportCarriesThePagesCheck(){
            const long MiB=1024*1024;
            var files=new List<(string,long)>{("a/Build/x.data.unityweb",90*MiB),("a/index.html",10*MiB)};
            Report report=JsonUtility.FromJson<Report>(AsteriaBuildReport.Describe("WebGL",100*MiB,AsteriaQualityBudget.OneGigabyte,Packed,files,null));
            Assert.IsTrue(report.pages.applies);
            Assert.AreEqual(100*MiB,report.pages.totalBytes);
            Assert.AreEqual(1024*MiB,report.pages.repositoryBudgetBytes);
            Assert.AreEqual(90*MiB,report.pages.largestFileBytes);
            Assert.AreEqual(100*MiB,report.pages.fileLimitBytes);
            Assert.IsTrue(report.pages.fileWarning);
            Assert.IsTrue(report.pages.ok);
            Assert.AreEqual(0.0977f,report.pages.repositoryRatio,0.0001f);
            Report local=JsonUtility.FromJson<Report>(AsteriaBuildReport.Describe("WebGL",100*MiB,AsteriaQualityBudget.TwoGigabytes,Packed,files,null));
            Assert.IsFalse(local.pages.applies);
        }
    }

    /// <summary>
    /// キット資産（Blender~/build_kit.py の出力）の契約。FBX の再読み込み、kit.json との一致（寸法・三角形・LOD・SHA-256）、取り込み設定、ティアの適用と復元。
    /// DevelopmentDocs/Plans/AsteriaBlenderKit.md「検証」。
    /// </summary>
    public sealed class AsteriaKitAssetTests{
        // キャッシュしない: Domain Reload を挟まない連続実行で、作り直した kit.json を読み続けるため。
        private static AsteriaKitManifest Manifest=>AsteriaKitManifest.Load();

        private static Mesh LoadMesh(AsteriaKitManifest.Variant v,int lod){
            string path=AsteriaKitImport.Folder+"/"+v.file;
            string name=Path.GetFileNameWithoutExtension(path)+"_LOD"+lod;
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().FirstOrDefault(m=>m.name==name);
        }

        private static int Triangles(Mesh mesh){
            int n=0;
            for(int s=0;s<mesh.subMeshCount;s++){n+=(int)(mesh.GetIndexCount(s)/3);}
            return n;
        }

        [Test]
        public void FilesMatchTheDeterminismManifest(){
            foreach(AsteriaKitManifest.TextureFile texture in Manifest.sheet.textures){
                Assert.AreEqual(texture.sha256,AsteriaKitManifest.Sha256(AsteriaKitImport.Folder+"/"+texture.file),texture.file);
            }
            foreach(AsteriaKitManifest.TypeEntry type in Manifest.types){
                foreach(AsteriaKitManifest.Variant v in type.variants){
                    Assert.AreEqual(v.sha256,AsteriaKitManifest.Sha256(AsteriaKitImport.Folder+"/"+v.file),v.file);
                }
            }
        }

        [Test]
        public void FbxFilesReloadWithAllLodsMatchingTheManifest(){
            CollectionAssert.IsSubsetOf(GrammarTypes.Keys.Select(g=>KitName(g)).ToList(),Manifest.types.Select(t=>t.type).ToList(),"grammar の建物 10 種はすべてキットにある（M2）");
            CollectionAssert.IsSubsetOf(new[]{"RingBay","Spire","SubSpire"},Manifest.types.Select(t=>t.type).ToList(),"リングの区画・スパイア・副塔");
            foreach(AsteriaKitManifest.TypeEntry type in Manifest.types){
                Assert.GreaterOrEqual(type.variants.Count,2,type.type);
                foreach(AsteriaKitManifest.Variant v in type.variants){
                    int previous=int.MaxValue;
                    for(int lod=0;lod<=2;lod++){
                        Mesh mesh=LoadMesh(v,lod);
                        Assert.IsNotNull(mesh,v.file+" LOD"+lod);
                        AsteriaKitManifest.Lod expected=v.lods[lod];
                        Assert.AreEqual(expected.triangles,Triangles(mesh),v.file+" LOD"+lod+" の三角形");
                        Assert.LessOrEqual(Triangles(mesh),previous,"LOD が下がるほど三角形は増えない: "+v.file+" LOD"+lod);
                        previous=Triangles(mesh);
                        // Blender の Z up（x, y, z）→ Unity の Y up。足元は y=0、幅は x、奥行きは z。
                        float[] b=expected.bounds;
                        Vector3 size=mesh.bounds.size;
                        Assert.AreEqual(b[3]-b[0],size.x,0.05f,v.file+" LOD"+lod+" の幅");
                        Assert.AreEqual(b[5]-b[2],size.y,0.05f,v.file+" LOD"+lod+" の高さ");
                        Assert.AreEqual(b[4]-b[1],size.z,0.05f,v.file+" LOD"+lod+" の奥行き");
                        Assert.AreEqual(b[2],mesh.bounds.min.y,0.05f,v.file+" の足元の高さ");
                    }
                }
            }
        }

        /// <summary>grammar の建物の型（小文字）→ 公称の寸法で作った建物。キットの型の名前は <see cref="KitName"/>。</summary>
        private static readonly Dictionary<string,CityBuilding> GrammarTypes=new Dictionary<string,CityBuilding>{
            {"tower",new CityBuilding{Key=7,Type="tower",W=48,D=48,H=200,HasPodium=true,PodiumW=80,PodiumD=80,PodiumH=20}},
            {"slab",new CityBuilding{Key=7,Type="slab",W=96,D=80,H=60}},
            {"court",new CityBuilding{Key=7,Type="court",W=96,D=96,H=40}},
            {"stepcourt",new CityBuilding{Key=7,Type="stepcourt",W=96,D=96,H=48}},
            {"block",new CityBuilding{Key=7,Type="block",W=64,D=64,H=60}},
            {"terrace",new CityBuilding{Key=7,Type="terrace",W=96,D=72,H=36}},
            {"campus",new CityBuilding{Key=7,Type="campus",W=96,D=96,H=24}},
            {"civic",new CityBuilding{Key=7,Type="civic",W=80,D=80,H=36}},
            {"hall",new CityBuilding{Key=7,Type="hall",W=96,D=64,H=16}},
            {"works",new CityBuilding{Key=7,Type="works",W=80,D=60,H=20}},
        };

        /// <summary>高さは設備・煙突・天窓がつく（hall・works）、または建物の鍵で 0.8〜1.2 倍に変わる（campus）ので、足元（幅・奥行き）だけを grammar と比べる型。</summary>
        private static readonly HashSet<string> FootprintOnly=new HashSet<string>{"hall","works","campus"};

        private static string KitName(string grammarType){
            switch(grammarType){
                case "stepcourt":return "StepCourt";
                default:return char.ToUpperInvariant(grammarType[0])+grammarType.Substring(1);
            }
        }

        [Test]
        public void EveryGrammarTypeHasAKitShapeWithTheSameFootprint(){
            foreach(KeyValuePair<string,CityBuilding> pair in GrammarTypes){
                var boxes=new List<CityBox>();
                AsteriaCityGrammar.Parts(pair.Value,boxes);
                // grammar の箱は θ = 0 で、幅 W が「線の向き」（Y 軸、along）、奥行き D が X 軸（across）。キットの x = along、y = across として比べる。
                double minAlong=double.MaxValue,maxAlong=double.MinValue,minAcross=double.MaxValue,maxAcross=double.MinValue,maxZ=0;
                foreach(CityBox b in boxes){
                    minAlong=Math.Min(minAlong,b.Y-b.W/2);maxAlong=Math.Max(maxAlong,b.Y+b.W/2);minAcross=Math.Min(minAcross,b.X-b.D/2);maxAcross=Math.Max(maxAcross,b.X+b.D/2);maxZ=Math.Max(maxZ,b.Z1);
                }
                AsteriaKitManifest.TypeEntry type=Manifest.FindType(KitName(pair.Key));
                Assert.IsNotNull(type,pair.Key);
                foreach(AsteriaKitManifest.Variant v in type.variants){
                    float[] b=v.lods[0].bounds;
                    Assert.AreEqual(maxAlong-minAlong,b[3]-b[0],(maxAlong-minAlong)*0.06+1.0,pair.Key+" V"+v.variant+" の幅（along）は grammar の箱の展開と同じ");
                    Assert.AreEqual(maxAcross-minAcross,b[4]-b[1],(maxAcross-minAcross)*0.06+1.0,pair.Key+" V"+v.variant+" の奥行き（across）");
                    if(!FootprintOnly.Contains(pair.Key)){
                        Assert.AreEqual(maxZ,b[5]-b[2],maxZ*0.25,pair.Key+" V"+v.variant+" の高さ（設備・マストぶんの余裕 25%）");
                    }
                }
            }
        }

        [Test]
        public void FitRangesAreDeclaredPerType(){
            foreach(AsteriaKitManifest.TypeEntry type in Manifest.types){
                Assert.IsNotNull(type.fit,type.type);
                Assert.AreEqual(2,type.fit.horizontalScale.Length,type.type);
                Assert.AreEqual(2,type.fit.verticalScale.Length,type.type);
                bool mega=type.type=="RingBay"||type.type=="Spire"||type.type=="SubSpire";
                Assert.AreEqual(mega?50f:0.75f,type.fit.horizontalScale[0],1e-4f,type.type+" の水平の下限（リング・スパイアは実物の 1/100 なので約 100 倍）");
                Assert.Greater(type.fit.horizontalScale[1],type.fit.horizontalScale[0],type.type);
            }
        }

        [Test]
        public void EveryBuildingTypeResolvesThroughTheCatalogInEveryTier(){
            AsteriaKitCatalog master=AsteriaKitCatalogBuilder.BuildMaster();
            foreach(AsteriaQualityBudget tier in AsteriaQualityBudget.Tiers){
                AsteriaKitCatalog adopted=AsteriaKitCatalogBuilder.Adopt(master,tier);
                try{
                    foreach(string grammarType in GrammarTypes.Keys){
                        for(uint key=1;key<=60;key++){
                            Assert.IsTrue(adopted.TryResolve(KitName(grammarType),key,out AsteriaKitCatalog.Variant v),tier.Id+" "+grammarType);
                            Assert.IsTrue(v.Lods.All(m=>m==null),tier.Id+" "+grammarType+" は外装の様式だけ（メッシュなし）");
                            AsteriaKitCatalog.TypeEntry masterEntry=master.Find(KitName(grammarType));
                            Assert.AreEqual(masterEntry.Variants[v.Index].Style,v.Style,tier.Id+" "+grammarType+" の様式はマスターの同じ変種のもの");
                        }
                    }
                }finally{UnityEngine.Object.DestroyImmediate(adopted);}
            }
        }

        [Test]
        public void MeshesMatchTheNominalDimensions(){
            foreach(AsteriaKitManifest.TypeEntry type in Manifest.types){
                foreach(AsteriaKitManifest.Variant v in type.variants){
                    Mesh mesh=LoadMesh(v,0);
                    Assert.AreEqual(type.nominal.height,mesh.bounds.size.y,type.nominal.height*0.3f,v.file+" の高さは型の公称の範囲（変種で細部は変わる）");
                    Assert.LessOrEqual(mesh.bounds.size.x,type.nominal.width*1.1f,v.file);
                    Assert.LessOrEqual(mesh.bounds.size.z,type.nominal.depth*1.1f+6f,v.file+"（フィンの出っ張りぶんの余裕）");
                }
            }
        }

        [Test]
        public void MeshesCarryUvAndNormals(){
            foreach(AsteriaKitManifest.TypeEntry type in Manifest.types){
                foreach(AsteriaKitManifest.Variant v in type.variants){
                    for(int lod=0;lod<=2;lod++){
                        // isReadable=false なので頂点の値は読めない。UV の範囲は build_kit.py が出力時に検証する（assert_uv_range）。
                        Mesh mesh=LoadMesh(v,lod);
                        Assert.IsTrue(mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0),v.file+" LOD"+lod+" に UV0 がある");
                        Assert.IsTrue(mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Normal),v.file+" LOD"+lod+" に法線がある");
                    }
                }
            }
        }

        [Test]
        public void ImportSettingsMatchTheKitContract(){
            string[] paths=AsteriaKitTierScope.KitTexturePaths();
            Assert.AreEqual(4,paths.Length,"BaseColor・Normal・ORM・Emission");
            foreach(string path in paths){
                var importer=(TextureImporter)AssetImporter.GetAtPath(path);
                string name=Path.GetFileNameWithoutExtension(path);
                Assert.AreEqual(AsteriaKitImport.MasterTextureSize,importer.maxTextureSize,name+" の既定はマスターの大きさ");
                Assert.AreEqual(Manifest.sheet.resolution,AsteriaKitImport.MasterTextureSize,"kit.json と取り込みのマスターの大きさが同じ");
                Assert.AreEqual(TextureWrapMode.Repeat,importer.wrapMode,name);
                bool linear=name.EndsWith("_Normal",StringComparison.Ordinal)||name.EndsWith("_ORM",StringComparison.Ordinal);
                Assert.AreEqual(!linear,importer.sRGBTexture,name+" の色空間");
                if(name.EndsWith("_Normal",StringComparison.Ordinal)){Assert.AreEqual(TextureImporterType.NormalMap,importer.textureType);}
            }
            foreach(AsteriaKitManifest.TypeEntry type in Manifest.types){
                foreach(AsteriaKitManifest.Variant v in type.variants){
                    var model=(ModelImporter)AssetImporter.GetAtPath(AsteriaKitImport.Folder+"/"+v.file);
                    Assert.AreEqual(ModelImporterMaterialImportMode.None,model.materialImportMode,v.file);
                    Assert.AreEqual(AsteriaKitImport.IsInstanceFile(v.file),model.isReadable,v.file+"（instance だけ読み書き可能）");
                    Assert.IsFalse(model.importAnimation,v.file);
                }
            }
        }

        [Test]
        public void MasterCatalogHoldsEveryVariantWithItsStyleOrMeshes(){
            AsteriaKitCatalog master=AsteriaKitCatalogBuilder.BuildMaster();
            Assert.IsNotNull(master.Material);
            Assert.AreEqual("AsteriaStructure",master.Material.shader.name.Substring(master.Material.shader.name.LastIndexOf('/')+1));
            foreach(AsteriaKitManifest.TypeEntry type in Manifest.types){
                AsteriaKitCatalog.TypeEntry entry=master.Find(type.type);
                Assert.IsNotNull(entry,type.type);
                Assert.AreEqual(type.variants.Count,entry.MasterVariants);
                Assert.AreEqual(type.variants.Count,entry.Variants.Count);
                Assert.AreEqual(type.placement,entry.Placement,type.type);
                foreach(AsteriaKitCatalog.Variant variant in entry.Variants){
                    if(entry.Placement==AsteriaKitCatalog.FacadePlacement){
                        // 建物: 外装の様式だけを持ち、メッシュは持たない（作者の確認用の FBX はビルドに入れない）
                        Assert.IsTrue(variant.Lods.All(m=>m==null),type.type+" V"+variant.Index+" はメッシュを持たない");
                        AsteriaKitManifest.Facade f=type.variants[variant.Index].facade;
                        Assert.AreEqual(new[]{f.wall,f.top,f.topFloors,f.plinth,f.roof},new[]{variant.Style.Wall,variant.Style.Top,variant.Style.TopFloors,variant.Style.Plinth,variant.Style.Roof},type.type+" V"+variant.Index+" の様式は kit.json と同じ");
                    }
                    else{Assert.IsTrue(variant.Lods.All(m=>m!=null),type.type+" V"+variant.Index);}
                }
            }
        }

        /// <summary>
        /// トリムシートは見えている明るさで描く（材質の倍率は 1）: 帯ごとの平均（線形の輝度 × (1 − 0.65 × 金属度)。AsteriaStructurePass の Kind 3 と同じ式）が kit.json の bandAlbedo と一致し、
        /// 材質は法線マップを読む。Blender の look-dev（lookdev.py）と Unity が同じ材質に読めるための約束。
        /// </summary>
        [Test]
        public void TrimSheetIsAuthoredAtTheVisibleAlbedoAndTheMaterialReadsTheNormalMap(){
            AsteriaKitCatalog master=AsteriaKitCatalogBuilder.BuildMaster();
            Assert.AreEqual(new Vector4(1f,1f,1f,1f),master.Material.GetVector("_AsteriaStructureColor"),"材質の倍率は 1（AlbedoGain）");
            Assert.IsNotNull(master.NormalMap);
            Assert.AreEqual(master.NormalMap,master.Material.GetTexture("_ShipNormalMap"),"材質はカタログと同じ法線マップを読む");
            float[] target=Manifest.sheet.bandAlbedo;
            Assert.IsNotNull(target,"kit.json の sheet.bandAlbedo");
            Assert.AreEqual(8,target.Length);
            Texture2D baseColor=LoadRawPng("T_AsteriaTrim_BaseColor.png"),orm=LoadRawPng("T_AsteriaTrim_ORM.png");
            try{
                var linear=new float[256];
                for(int i=0;i<256;i++){float c=i/255f;linear[i]=c<=0.04045f?c/12.92f:Mathf.Pow((c+0.055f)/1.055f,2.4f);}
                Color32[] b=baseColor.GetPixels32(),o=orm.GetPixels32();
                int w=baseColor.width,bandHeight=baseColor.height/8;
                for(int band=0;band<8;band++){
                    // テクスチャの行 0 が下端で、帯 0 が最下段（v = 0〜1/8）
                    double sum=0;int count=0;
                    for(int y=band*bandHeight;y<(band+1)*bandHeight;y+=2){
                        for(int x=0;x<w;x+=2){
                            Color32 c=b[y*w+x];
                            sum+=(0.2126f*linear[c.r]+0.7152f*linear[c.g]+0.0722f*linear[c.b])*(1f-0.65f*o[y*w+x].b/255f);
                            count++;
                        }
                    }
                    Assert.AreEqual(target[band],sum/count,target[band]*0.03,"帯 "+band+" の平均の明るさ");
                }
            }finally{UnityEngine.Object.DestroyImmediate(baseColor);UnityEngine.Object.DestroyImmediate(orm);}
        }

        /// <summary>取り込みの圧縮を通さない PNG の画素（8 bit のまま）。</summary>
        private static Texture2D LoadRawPng(string file){
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false,true);
            Assert.IsTrue(texture.LoadImage(File.ReadAllBytes(AsteriaKitImport.TexturesFolder+"/"+file)),file);
            return texture;
        }

        [Test]
        public void TierAdoptionNarrowsVariantsAndLodsMonotonically(){
            AsteriaKitCatalog master=AsteriaKitCatalogBuilder.BuildMaster();
            long previousTriangles=-1;
            int previousVariants=-1;
            foreach(AsteriaQualityBudget tier in AsteriaQualityBudget.Tiers){
                AsteriaKitCatalog adopted=AsteriaKitCatalogBuilder.Adopt(master,tier);
                try{
                    long triangles=0;
                    int variants=0;
                    foreach(AsteriaKitCatalog.TypeEntry type in adopted.Types){
                        Assert.AreEqual(tier.AdoptedVariants(master.Find(type.Type).Variants.Count),type.Variants.Count,tier.Id+" "+type.Type);
                        Assert.AreEqual(master.Find(type.Type).MasterVariants,type.MasterVariants,"選択の分母はティアに依らない");
                        variants+=type.Variants.Count;
                        foreach(AsteriaKitCatalog.Variant variant in type.Variants){
                            for(int lod=0;lod<=2;lod++){
                                bool expected=type.Placement==AsteriaKitCatalog.InstancePlacement&&tier.AdoptsLod(lod);
                                Assert.AreEqual(expected,variant.Lods[lod]!=null,tier.Id+" "+type.Type+" LOD"+lod);
                                if(variant.Lods[lod]!=null){triangles+=Triangles(variant.Lods[lod]);}
                            }
                        }
                    }
                    Assert.Greater(variants,previousVariants,"採用範囲は広がるほど採用した変種の数が増える: "+tier.Id);
                    Assert.GreaterOrEqual(triangles,previousTriangles,"インスタンスのメッシュの三角形の合計は減らない: "+tier.Id);
                    previousVariants=variants;
                    previousTriangles=triangles;
                    // 同じ建物の鍵は、どのティアでも採用した変種のどれかに解決する（配置は不変、メッシュだけが写像で変わる）。
                    for(uint key=1;key<=200;key++){
                        Assert.IsTrue(adopted.TryResolve("Tower",key,out AsteriaKitCatalog.Variant resolved),tier.Id);
                        Assert.AreEqual(tier.SlotFor(AsteriaQualityBudget.MasterVariant(key,master.Find("Tower").MasterVariants),master.Find("Tower").MasterVariants),resolved.Index,tier.Id+" key="+key);
                    }
                }finally{UnityEngine.Object.DestroyImmediate(adopted);}
            }
        }

        [Test]
        public void TierScopeAppliesTheBudgetAndRestoresEverything(){
            string[] paths=AsteriaKitTierScope.KitTexturePaths();
            UnityEngine.Object[] preloadedBefore=PlayerSettings.GetPreloadedAssets();
            using(AsteriaKitTierScope scope=AsteriaKitTierScope.Begin(AsteriaQualityBudget.Web)){
                foreach(string path in paths){
                    Assert.AreEqual(1024,((TextureImporter)AssetImporter.GetAtPath(path)).maxTextureSize,path);
                }
                var tierCatalog=AssetDatabase.LoadAssetAtPath<AsteriaKitCatalog>(AsteriaKitCatalogBuilder.TierCatalogPath);
                Assert.IsNotNull(tierCatalog,"ティアのカタログが作られる");
                Assert.AreEqual("web",tierCatalog.Tier);
                Assert.IsTrue(PlayerSettings.GetPreloadedAssets().Contains(tierCatalog),"ビルドに入れるため preloaded に足される");
                Assert.IsTrue(tierCatalog.IsBuildTier,"ビルドのティアの印（読み込まれると Current になる）");
                Assert.IsTrue(tierCatalog.Types.All(t=>t.Variants.Count==2&&t.Variants.All(v=>t.Placement==AsteriaKitCatalog.FacadePlacement?v.Lods.All(m=>m==null):(v.Lods[0]==null&&v.Lods[1]!=null&&v.Lods[2]!=null))),"web は 2 変種・インスタンスは LOD1〜2、建物は様式だけ");
            }
            foreach(string path in paths){
                Assert.AreEqual(AsteriaKitImport.MasterTextureSize,((TextureImporter)AssetImporter.GetAtPath(path)).maxTextureSize,path+" がマスターへ戻る");
            }
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<AsteriaKitCatalog>(AsteriaKitCatalogBuilder.TierCatalogPath),"一時資産が消える");
            CollectionAssert.AreEqual(preloadedBefore,PlayerSettings.GetPreloadedAssets(),"preloaded assets が元に戻る");
            Assert.AreEqual(AsteriaKitImport.MasterTextureSize,AsteriaKitImport.TextureMaxSize);
        }
    }
}
