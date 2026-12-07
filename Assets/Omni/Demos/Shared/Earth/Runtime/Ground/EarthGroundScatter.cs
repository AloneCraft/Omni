using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.VirtualObject;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Earth{
    /// <summary>
    /// 地表の岩(<see cref="EarthGroundScatterModel"/>)を、カメラの近くの区画(約 76 m)だけ作る。地球の Root の子(回転なし、原点は地球の中心)に付ける。
    /// 区画は Logical の子として置き、メッシュを Scene BRG に登録する(Scene には保存しない)。Edit Mode でも動く(撮影が使う)。
    /// <para>
    /// VO としての段: 「なし」と「岩」の 2 段。区画を作る範囲は距離ではなく画素で決める: 代表の岩(直径 <see cref="RockDiameter"/> m)が
    /// <see cref="RockPixels"/> 画素に見える距離を、<see cref="MinimumRange"/>〜<see cref="MaximumRange"/> に収めた値。
    /// 足元の地面からの高さがこの範囲を超えたら、全部片付ける。
    /// </para>
    /// <para>
    /// 跳ばない出し入れ: 岩は EarthRock.shader が、範囲の <see cref="FadeStartFraction"/>〜<see cref="FadeEndFraction"/> 倍の距離で
    /// 足元の点へ縮めて消す(画面の上で急に現れない)。区画は、その区画の岩が範囲に入りうるとき(中心までの距離 − 半対角線 ≤ 範囲)に作り、
    /// 範囲の <see cref="ReleaseFactor"/> 倍を超えたら片付ける。片付けるときは BRG の登録を解いて描画を止め、数フレーム後に破棄する。
    /// </para>
    /// 限界: 岩は影を落とさない(太陽の Light は影なし)。足元の暗がりはシェーダーで近似する。区画を作るのは 1 台のカメラ(<see cref="Viewer"/>)の周りだけ。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed partial class EarthGroundScatter:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        public const double RockDiameter=0.8,RockPixels=6,MinimumRange=40,MaximumRange=240,ReleaseFactor=1.3;
        /// <summary>
        /// 近くの木の範囲: 代表の樹冠(直径 6 m)が 6 画素に見える距離を、60〜80 m に収める。
        /// 森の形(手続きの木を 1 本ずつ)では、80 m で約 560 本・約 340 万頂点(細部の段を使って)。その先は遠くの木(木の絵)。
        /// (150〜300 m では約 7,700 本になり、いちばん軽い形でも約 4,600 万頂点で重すぎる。2026-11-17 利用者と決めた)
        /// </summary>
        public const double TreeDiameter=6,TreeMinimumRange=60,TreeMaximumRange=80;
        /// <summary>遠くの木の範囲: 樹冠(直径 6 m)が 2 画素に見える距離を、600〜1,500 m に収める。</summary>
        public const double FarTreePixels=2,FarTreeMinimumRange=600,FarTreeMaximumRange=1500;
        /// <summary>岩を縮め始める距離・消し終わる距離(範囲に対する割合)。</summary>
        public const float FadeStartFraction=0.6f,FadeEndFraction=0.9f;
        /// <summary>1 フレームに、時間予算にかかわらず作る区画の数(最低保証)。</summary>
        public const int TilesPerFrame=2,FarTilesPerFrame=8;
        /// <summary>1 フレームに作る区画の数の上限(時間予算の範囲で、ここまで増やす)。</summary>
        public const int MaximumTilesPerFrame=8,MaximumFarTilesPerFrame=64;
        /// <summary>
        /// 先読み: 木の区画は、見え始める距離より外で、カメラの動きに先回りして作る。余裕は、範囲の外へ(近く 24 m、遠く 150 m)と、
        /// 進む向きへ(速さ × 0.8 秒、最大 600 m)。木は範囲の外では、描かれない(シェーダーが消す)ので、先に作っても見えない。
        /// </summary>
        public const double NearCreateMargin=24,FarCreateMargin=150,LookaheadSeconds=0.8,MaximumLookahead=600;
        /// <summary>近くの木の先読みの上限(m)。近くの木は 1 区画で 160 本ほどの置き物を作るので重い(約 15 ms)。先読みを長くすると、見えない区画を作りすぎる(測った)。</summary>
        public const double NearMaximumLookahead=60;
        /// <summary>遠くの木を間引く帯(範囲に対する割合)。木ごとに間引く距離をずらし、1 本ずつ消える。縮めて消すのはやめた。</summary>
        public const float FarThinStartFraction=0.55f,FarThinEndFraction=0.85f;
        /// <summary>細部の段の切り替え距離の、木ごとのずれ(± の割合)と、行き来でちらつかないための幅(m)。</summary>
        public const float DetailJitter=0.15f,DetailHysteresis=3f;
        /// <summary>登録を解いてから破棄するまでのフレーム数(解除と同じフレームの破棄を避ける)。</summary>
        private const int DeferredDestructionFrames=30;
        private static readonly int FadeId=Shader.PropertyToID("_EarthScatterFade");
        private static readonly int TreeFadeId=Shader.PropertyToID("_EarthTreeFade");
        private static readonly int TreeFarFadeId=Shader.PropertyToID("_EarthTreeFarFade");

        [SerializeField] private EarthScatterKind kind=EarthScatterKind.Rocks;
        [SerializeField] private Material material;
        /// <summary>近くの木の影の材質(EarthTreeShadow。区画のメッシュの 2 つ目の submesh を描く)。木以外と、無いときは影なし。</summary>
        [SerializeField] private Material shadowMaterial;
        /// <summary>基準のカメラ(Scene の物)。空なら地表の部品の口(<see cref="EarthSurfaceSetup.Viewer"/>)を使う。Prefab の中では空にしておく。</summary>
        [SerializeField] private Camera viewer;
        [SerializeField] private EarthSurfaceSetup surface;

        private sealed class Tile{
            public GameObject Owner;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public RadialBatchInstanceHandle Handle;
            public int Rocks;
            /// <summary>森の形(<see cref="Forest"/>)のときの木(1 本 = 1 つの置き物)。</summary>
            public List<ForestTree> Trees;
            /// <summary>まとめ描きの木の本数(まとめ描きでなければ 0)。</summary>
            public int BatchedTrees;
            /// <summary>森の形のときの下草(<see cref="EarthForestUndergrowth"/>。区画の子の置き物 1 つ)。</summary>
            public Mesh CoverMesh;
            public MeshRenderer CoverRenderer;
            public RadialBatchInstanceHandle CoverHandle;
        }

        /// <summary>森の木 1 本。足元(天体座標、m)と、今の細部の段。</summary>
        private sealed class ForestTree{
            public GameObject Owner;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public RadialBatchInstanceHandle Handle;
            public int Kind,Variant,Detail;
            public double X,Y,Z;
            /// <summary>-1〜1。木の位置から決める(決定論)。細部の段の切り替え距離のずれに使う。</summary>
            public float Jitter;
        }

        /// <summary>
        /// 森の形の木の種類(トウヒ、カラマツ、ブナ、白樺、カエデの順)。5 つそろうと、近くの木(<see cref="EarthScatterKind.Trees"/>)を
        /// 円錐の結合メッシュではなく、手続きの木を 1 本ずつ BRG のインスタンシングで描く(描き方 A。DevelopmentDocs/Plans/ProceduralTreeDesign.md)。
        /// </summary>
        [SerializeField] private Omni.ProceduralTree.ProceduralTreeSpecies[] forestSpecies;
        /// <summary>手続きの木のシェーダーを使う資産の材質(BRG の sidecar の元。実行時の材質はこの sidecar の shader へ写して描く)。</summary>
        [SerializeField] private Material forestTemplate;
        /// <summary>細部の段を切り替える距離(m)。これより近いと EarthForestLibrary.Details の 1 段目、次が 2 段目、その先が 3 段目。</summary>
        public static readonly float[] ForestDetailDistances={25f,50f};
        private EarthForestLibrary forestLibrary;
        private static readonly int ForestFadeId=Shader.PropertyToID("_ProceduralTreeFade");

        private bool Forest=>this.kind==EarthScatterKind.Trees&&this.forestSpecies!=null&&this.forestSpecies.Length>=5&&this.forestTemplate!=null;
        /// <summary>
        /// 遠くの木を木の絵(インポスター)で描くか。種類が 5 つそろった遠くの木の部品。材質は EarthTreeImpostor.shader。
        /// 初めに一度、全部の種類 × 種の木の絵を撮り(撮るための木の形と絵はすぐ捨てる)、GPU の 2 枚の絵を global に置く。
        /// </summary>
        private bool ForestFar=>this.kind==EarthScatterKind.TreesFar&&this.forestSpecies!=null&&this.forestSpecies.Length>=5;
        // 実行時だけの値(Editor の再読み込みで private の欄も保存されるので、保存しない印を付ける。付けないと null が長さ 0 の配列になる)
        [NonSerialized] private Omni.ProceduralTree.ProceduralTreeImpostorAtlas impostors;
        [NonSerialized] private float[] speciesHeights;
        private static readonly int ImpostorAlbedoId=Shader.PropertyToID("_EarthTreeImpostorAlbedo");
        private static readonly int ImpostorNormalId=Shader.PropertyToID("_EarthTreeImpostorNormal");
        private static readonly int ImpostorLayoutId=Shader.PropertyToID("_EarthTreeImpostorLayout");
        /// <summary>木の絵を撮るのにかかった時間(ミリ秒。撮っていなければ 0)。</summary>
        public double ImpostorBakeMilliseconds{get;private set;}
        /// <summary>木の絵の GPU の大きさ(バイト)。</summary>
        public long ImpostorBytes=>this.impostors?.Bytes??0;
        public int ForestTreeCount{get;private set;}
        public int ForestMeshCount=>this.forestLibrary?.MeshCount??0;

        /// <summary>近くの木を森の形(手続きの木を 1 本ずつ)にする。</summary>
        public void ConfigureForest(Omni.ProceduralTree.ProceduralTreeSpecies[] species,Material template){
            this.forestSpecies=species;this.forestTemplate=template;
        }

        private EarthGroundScatterModel model;
        private L.Transform pose;
        private readonly Dictionary<long,Tile> tiles=new Dictionary<long,Tile>();
        /// <summary>形を別のスレッドで作っている最中の岩の区画(<see cref="StartRockBuild"/>)。</summary>
        private sealed class PendingRocks{
            public System.Threading.Tasks.Task<EarthGroundScatterModel.MeshData> Task;
            public EarthGroundScatterModel.Frame Frame;
            public List<EarthGroundScatterModel.Rock> Rocks;
        }
        // 区画の形の入れ物と岩の一覧の置き場(主スレッドだけが出し入れする)。同期で作る区画は syncMeshData を使い回す。
        private readonly Stack<EarthGroundScatterModel.MeshData> meshDataPool=new Stack<EarthGroundScatterModel.MeshData>();
        private readonly Stack<List<EarthGroundScatterModel.Rock>> rockListPool=new Stack<List<EarthGroundScatterModel.Rock>>();
        private readonly EarthGroundScatterModel.MeshData syncMeshData=new EarthGroundScatterModel.MeshData();
        private readonly List<EarthGroundScatterModel.Rock> forestTreeScratch=new List<EarthGroundScatterModel.Rock>();
        private readonly EarthForestUndergrowth.MeshData coverData=new EarthForestUndergrowth.MeshData();
        private readonly Dictionary<long,PendingRocks> building=new Dictionary<long,PendingRocks>();
        private readonly List<long> finished=new List<long>();
        /// <summary>同時に形を作る岩の区画の数の上限。</summary>
        private const int MaximumRockBuilds=8;
        private readonly Queue<(int Frame,GameObject Owner,Mesh Mesh,List<ForestTree> Trees)> deferred=new Queue<(int,GameObject,Mesh,List<ForestTree>)>();
        // 外した森の木の置き物の置き場。木の GameObject を作る・壊すのが森の近くで 1 フレーム 10 ms を超えた(2026-11-22)ので、
        // 区画を壊すときに木だけを外して取っておき、次の区画で使い回す。取っておくのは BRG から外して 30 フレーム後
        // (同じ Renderer を同じ反映の中で外して足すと、BRG が全部を作り直すため)。
        private readonly Stack<ForestTree> treePool=new Stack<ForestTree>();
        private const int MaximumPooledTrees=8192;
        // 森でない区画(岩・遠くの木の絵など)の置き物の置き場。遠くの木の区画は上空 20 秒で 3,000 個以上作られ、作る手間が 1 フレーム 3〜5 ms だった(2026-11-22)。
        private readonly Stack<(GameObject Owner,L.Transform Pose,MeshFilter Filter,MeshRenderer Renderer)> tileOwnerPool=new Stack<(GameObject,L.Transform,MeshFilter,MeshRenderer)>();
        private const int MaximumPooledTileOwners=1024;
        /// <summary>使い回した区画の置き物の数と、新しく作った数(試験・測定用)。</summary>
        public int TilesReused{get;private set;}
        public int TilesCreated{get;private set;}
        /// <summary>使い回した木の数と、新しく作った木の数(試験・測定用)。</summary>
        public int TreesReused{get;private set;}
        public int TreesCreated{get;private set;}
        private readonly HashSet<long> candidates=new HashSet<long>();
        private readonly List<(double Distance,long Key)> wanted=new List<(double,long)>();
        private readonly List<long> release=new List<long>();
        private int frame;

        /// <summary>区画を作る範囲(m)。</summary>
        public double BuildRange{get;private set;}=MaximumRange;
        /// <summary>区画を作る範囲(m)。範囲 + 先読みの余裕(岩は余裕なし)。</summary>
        public double CreateRange{get;private set;}=MaximumRange;
        private double lookaheadMeters;
        public double ReleaseRange=>(this.CreateRange+this.lookaheadMeters)*ReleaseFactor;
        public Camera Viewer=>this.viewer!=null?this.viewer:this.surface!=null?this.surface.Viewer:null;
        public int TileCount=>this.tiles.Count;
        /// <summary>まだ作っていない、範囲の中の区画の数(撮影の待ちに使う)。</summary>
        public int PendingCount{get;private set;}
        public int RockCount{get;private set;}
        public int VertexCount{get;private set;}
        /// <summary>最後に区画を 1 つ作るのにかかった時間(ミリ秒)。</summary>
        public double LastBuildMilliseconds{get;private set;}

        // 計測用(EarthFlight の旗 scatterlog が読む)。木が「間に合わず現れる」かどうかを数で見る。
        /// <summary>このフレームに作った区画の数と、それにかかった時間(ミリ秒)。</summary>
        public int BuiltThisFrame{get;private set;}
        public double BuildMillisecondsThisFrame{get;private set;}
        /// <summary>これまでに作った区画のうち、作った時点で、すでに木が見え始める距離の内側にあった数。</summary>
        public int LateBuilds{get;private set;}
        /// <summary>いちばん遅れた距離(m。木が見え始める距離 − 作った時点の区画までの距離の最大)。</summary>
        public double WorstLatenessMeters{get;private set;}
        /// <summary>カメラの速さ(m/s。前のフレームとの差から。なめらかにしてある)。</summary>
        public double SpeedMetersPerSecond{get;private set;}
        private double previousEyeX,previousEyeY,previousEyeZ,previousEyeTime=double.NaN;
        private double eyeX,eyeY,eyeZ,velocityX,velocityY,velocityZ;
        /// <summary>
        /// 遅れの基準の距離(m)。これより内側に入ってから区画を作ったら「遅れ」と数える。直す前後で同じ値で比べるため、固定してある:
        /// 近くの木は範囲の 0.9 倍(消える帯の外側)、遠くの木は範囲の 0.85 倍(直した後の間引く帯の外側)。
        /// </summary>
        public double VisibleDistance=>this.kind==EarthScatterKind.TreesFar?this.BuildRange*0.85:this.BuildRange*0.9;

        /// <summary>近くの木の、先に作る処理が終わったか(近くの木でなければ true)。</summary>
        public bool PrewarmComplete=>!this.Forest||(this.forestLibrary!=null&&this.forestLibrary.PrewarmComplete);

        /// <summary>計測の数を 0 に戻す(区画はそのまま)。</summary>
        public void ResetMeasurement(){this.LateBuilds=0;this.WorstLatenessMeters=0;}
        /// <summary>岩を置いていない理由(置いているか、置く範囲の外なら null)。</summary>
        public string Status{get;private set;}

        public void Configure(Material rockMaterial,Camera viewerCamera,EarthSurfaceSetup surfaceSetup,EarthScatterKind scatterKind=EarthScatterKind.Rocks,Material treeShadowMaterial=null){
            this.material=rockMaterial;this.viewer=viewerCamera;this.surface=surfaceSetup;this.kind=scatterKind;this.shadowMaterial=treeShadowMaterial;
        }

        public EarthScatterKind Kind=>this.kind;

        private int FadeProperty=>this.kind==EarthScatterKind.Trees?TreeFadeId:this.kind==EarthScatterKind.TreesFar?TreeFarFadeId:FadeId;

        /// <summary>種類ごとの範囲(m)。</summary>
        public static double RangeFor(EarthScatterKind kind,double fovRadians,double screenHeight){
            if(kind==EarthScatterKind.Rocks){return RangeFor(fovRadians,screenHeight);}
            if(kind==EarthScatterKind.TreesFar){
                if(!(screenHeight>0)||!(fovRadians>0)){return FarTreeMaximumRange;}
                double far=VirtualObjectSelector.DistanceForPixels(TreeDiameter,FarTreePixels,fovRadians,screenHeight);
                return double.IsFinite(far)?Math.Clamp(far,FarTreeMinimumRange,FarTreeMaximumRange):FarTreeMaximumRange;
            }
            if(!(screenHeight>0)||!(fovRadians>0)){return TreeMaximumRange;}
            double distance=VirtualObjectSelector.DistanceForPixels(TreeDiameter,RockPixels,fovRadians,screenHeight);
            return double.IsFinite(distance)?Math.Clamp(distance,TreeMinimumRange,TreeMaximumRange):TreeMaximumRange;
        }

        /// <summary>実行時に作る区画の材質を、BRG の sidecar の生成へ知らせる。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.material!=null){destination.Add(this.material);}
            if(this.shadowMaterial!=null&&(this.kind==EarthScatterKind.Trees||this.kind==EarthScatterKind.Rocks)){destination.Add(this.shadowMaterial);}
            if(this.Forest){
                destination.Add(this.forestTemplate);
                if(this.forestBatching&&this.CanBatchForest()){
                    // まとめ描きの木は BRG で描かないので、木の材質は知らせない。BRG で描くのは下草(トウヒの小枝の材質)だけ。
                    // 実行時に作った材質は、BRG に登録した部品が使っているときだけ許される。使っていない樹皮の材質を知らせると、
                    // Scene BRG が「保存された資産ではない材質」で全体を止めた(2026-11-22、下草・岩・遠くの木が BRG で描かれなくなった)。
                    Material spray=this.forestLibrary?.SprayOf(EarthForestLibrary.Kind.Spruce);
                    if(spray!=null){destination.Add(spray);}
                }else{
                    this.forestLibrary?.CollectMaterials(destination);
                }
            }
        }

        /// <summary>範囲(m): 代表の岩が <see cref="RockPixels"/> 画素に見える距離を、最小〜最大に収めた値。</summary>
        public static double RangeFor(double fovRadians,double screenHeight){
            if(!(screenHeight>0)||!(fovRadians>0)){return MaximumRange;}
            double distance=VirtualObjectSelector.DistanceForPixels(RockDiameter,RockPixels,fovRadians,screenHeight);
            return double.IsFinite(distance)?Math.Clamp(distance,MinimumRange,MaximumRange):MaximumRange;
        }

        private void OnDisable(){
            this.ReleaseAll();
            this.DisposeForestBatching();
            this.Flush(true);
            while(this.treePool.Count>0){DestroyNow(this.treePool.Pop().Owner);}
            while(this.tileOwnerPool.Count>0){DestroyNow(this.tileOwnerPool.Pop().Owner);}
            this.model=null;
            Shader.SetGlobalVector(this.FadeProperty,Vector4.zero);
            if(this.forestLibrary!=null){
                Shader.SetGlobalVector(ForestFadeId,Vector4.zero);
                this.forestLibrary.Dispose();
                this.forestLibrary=null;
            }
            if(this.impostors!=null){
                Shader.SetGlobalVector(ImpostorLayoutId,Vector4.zero);
                this.impostors.Dispose();
                this.impostors=null;
            }
        }

        // 木の絵を撮る(無いか、GPU の絵が失われたとき)。URP がまだ一度も描いていなければ撮れないので、次のフレームを待つ。
        private bool EnsureImpostors(){
            if(this.impostors!=null&&this.impostors.IsValid){return true;}
            if(string.IsNullOrEmpty(Shader.globalRenderPipeline)){return false;}
            this.impostors?.Dispose();
            var watch=System.Diagnostics.Stopwatch.StartNew();
            using(var library=new EarthForestLibrary(this.forestSpecies)){
                this.speciesHeights=library.SpeciesHeights();
                this.impostors=library.BakeImpostors();
            }
            this.ImpostorBakeMilliseconds=watch.Elapsed.TotalMilliseconds;
            Vector2Int tiles=this.impostors.Tiles;
            Shader.SetGlobalTexture(ImpostorAlbedoId,this.impostors.Albedo);
            Shader.SetGlobalTexture(ImpostorNormalId,this.impostors.Normal);
            Shader.SetGlobalVector(ImpostorLayoutId,new Vector4(tiles.x,tiles.y,this.impostors.TreesPerRow,1));
            return true;
        }

        private void Update(){
            this.frame++;
            using(FlushMarker.Auto()){this.Flush(false);}
            this.Step();
#if UNITY_EDITOR
            // Edit Mode: 作りかけ・破棄待ちの区画がある間だけ、次のフレームを頼む。
            if(!Application.isPlaying&&(this.PendingCount>0||this.deferred.Count>0)){UnityEditor.EditorApplication.QueuePlayerLoopUpdate();}
#endif
        }

        private void Step(){
            this.PendingCount=0;
            if(this.material==null||this.surface==null){this.Fail("岩の材質・地表の参照がありません。EarthSceneBuilder を実行してください。");return;}
            if(this.surface.Usage!=EarthUsage.Landing){
                // 遠くから見るだけの地球には置かない(作った区画も片付ける)
                if(this.tiles.Count>0){this.ReleaseAll();}
                this.Status="遠くから見るだけの設定なので置きません。";
                return;
            }
            Camera camera=this.Viewer;
            if(camera==null){this.Fail("基準のカメラがありません。地球の EarthSurfaceSetup の Viewer に渡すか、MainCamera の札のカメラを置いてください。");return;}
            var heights=this.surface.Heights;
            if(heights==null){this.Fail("地表がまだ用意されていません。");return;}
            if(this.model==null||!ReferenceEquals(this.model.Heights,heights)||this.model.Kind!=this.kind){
                // 高さの正本が替わった(地表を用意し直した)ら、作った区画は全部古い。
                this.ReleaseAll();
                this.model=new EarthGroundScatterModel(heights,EarthDefinition.RadiusMeters,EarthGroundScatterModel.DefaultSeed,this.kind);
            }
            if(!this.TryViewer(out double ex,out double ey,out double ez)){this.Fail("カメラの位置を Logical から求められません。");return;}
            this.UpdateSpeed(ex,ey,ez);
            this.Status=null;
            this.lookaheadMeters=0;
            this.BuildRange=RangeFor(this.kind,camera.fieldOfView*Math.PI/180.0,camera.pixelHeight);
            if(this.kind==EarthScatterKind.TreesFar){
                // 遠くの木: 範囲の端(範囲の 0.55〜0.85 倍)で、木ごとに距離をずらして 1 本ずつ間引き(縮めて消すと、木が地面から伸びて見えた)、
                // 近くの木が消える距離(近くの木の範囲の 0.6〜0.9 倍)で画面のディザで現す(同じ木が入れ替わる)
                double nearTrees=RangeFor(EarthScatterKind.Trees,camera.fieldOfView*Math.PI/180.0,camera.pixelHeight);
                Shader.SetGlobalVector(TreeFarFadeId,new Vector4((float)(this.BuildRange*FarThinStartFraction),(float)(this.BuildRange*FarThinEndFraction),(float)(nearTrees*FadeStartFraction),(float)(nearTrees*FadeEndFraction)));
            }else{
                Shader.SetGlobalVector(this.FadeProperty,new Vector4((float)(this.BuildRange*FadeStartFraction),(float)(this.BuildRange*FadeEndFraction),0,0));
            }
            if(this.kind==EarthScatterKind.TreesFar&&!this.ForestFar){this.Fail("遠くの木には、森の木の種類(5 つ)が要ります。EarthSceneBuilder を実行してください。");return;}
            if(this.ForestFar&&!this.EnsureImpostors()){this.Fail("木の絵を撮るのを待っています(URP がまだ描いていません)。");return;}
            // 先読みの余裕(岩は今までどおり余裕なし)
            double margin=this.kind==EarthScatterKind.TreesFar?FarCreateMargin:this.kind==EarthScatterKind.Trees?NearCreateMargin:0;
            this.CreateRange=this.BuildRange+margin;
            if(this.kind!=EarthScatterKind.Rocks){this.lookaheadMeters=Math.Clamp(this.SpeedMetersPerSecond*LookaheadSeconds,0,this.kind==EarthScatterKind.Trees?NearMaximumLookahead:MaximumLookahead);}
            if(this.Forest){
                if(this.forestLibrary==null){this.forestLibrary=new EarthForestLibrary(this.forestSpecies);}
                // 手続きの木は、範囲の端で画面のディザで消す(遠くの木の絵が、同じ距離で残りの画素に現れる)
                Shader.SetGlobalVector(ForestFadeId,new Vector4((float)(this.BuildRange*FadeStartFraction),(float)(this.BuildRange*FadeEndFraction),0,0));
            }
            double r=Math.Sqrt(ex*ex+ey*ey+ez*ez);
            double ux=ex/r,uy=ey/r,uz=ez/r;
            double above=r-EarthDefinition.RadiusMeters-Math.Max(0,this.model.GroundMeters(ux,uy,uz));
            // 目の高さが範囲(+余裕)より上なら、まだ区画は要らない。先読みの分だけ、高さが下がる向きにも早めに作り始める。
            bool near=above<=this.CreateRange+this.lookaheadMeters;
            // 近くの木の模様とメッシュを、使う前に 1 つずつ作っておく(初めて使うときに作ると、そのフレームが止まる)。高さが 30 km より下で始める。
            // (区画を作る範囲の外でも進める。範囲に入ってから始めると、間に合わない)
            // Play に入って 2 秒たってから: Play に入る途中(Scene BRG が Scene の材質を調べる前)や Edit Mode で作ると、実行時の木の材質が Scene に残り、
            // Scene BRG の Play 準備が「保存された資産ではない材質」で中断する(測るときに起きた)。
            if(this.Forest&&Application.isPlaying&&Time.timeSinceLevelLoad>2f&&above<30000){this.forestLibrary.PrewarmNext();}
            this.release.Clear();
            foreach(KeyValuePair<long,Tile> pair in this.tiles){
                if(!near||this.TileDistance(pair.Key,ux,uy,uz)>this.ReleaseRange){this.release.Add(pair.Key);}
            }
            foreach(KeyValuePair<long,PendingRocks> pair in this.building){
                if(!near||this.TileDistance(pair.Key,ux,uy,uz)>this.ReleaseRange){this.release.Add(pair.Key);}
            }
            using(ReleaseMarker.Auto()){foreach(long key in this.release){this.Release(key);}}
            if(!near){return;}
            this.FinishRockBuilds();
            using(CollectMarker.Auto()){this.CollectWanted(ux,uy,uz);}
            int built=0;
            // 最低保証の数は必ず作り、そのあとは時間予算(フレームの時間の一部)の間だけ、上限の数まで作る。
            // 遠くの木の区画は 1 つ 0.5 ms ほどなので、遅いフレーム(Editor の 100 ms)でも、予算を使えば追いつける。
            bool far=this.kind==EarthScatterKind.TreesFar;
            int minimum=far?FarTilesPerFrame:TilesPerFrame,maximum=this.kind==EarthScatterKind.Rocks?minimum:far?MaximumFarTilesPerFrame:MaximumTilesPerFrame;
            double budgetMilliseconds=this.kind==EarthScatterKind.Rocks?0:Math.Clamp(Time.unscaledDeltaTime*1000.0*(far?0.15:0.10),far?3.0:2.0,far?14.0:8.0);
            var frameWatch=System.Diagnostics.Stopwatch.StartNew();
            foreach(var (_,key) in this.wanted){
                if(built>=maximum||(built>=minimum&&frameWatch.Elapsed.TotalMilliseconds>=budgetMilliseconds)){break;}
                if(this.kind==EarthScatterKind.Rocks&&this.building.Count>=MaximumRockBuilds){break;}
                // 遅れは、目から区画までの距離(高さを含む)で数える。木のシェーダーの距離も、目からの距離。
                double surfaceDistance=this.TileDistance(key,ux,uy,uz),height=Math.Max(0,above);
                double lateness=this.VisibleDistance-Math.Sqrt(surfaceDistance*surfaceDistance+height*height);
                if(lateness>0){this.LateBuilds++;this.WorstLatenessMeters=Math.Max(this.WorstLatenessMeters,lateness);}
                using(CreateMarkers[(int)this.kind].Auto()){
                    if(this.kind==EarthScatterKind.Rocks){this.StartRockBuild(key);}else{this.Create(key);}
                }
                built++;
            }
            this.BuiltThisFrame=built;
            this.BuildMillisecondsThisFrame=frameWatch.Elapsed.TotalMilliseconds;
            // 形を作っている最中の岩の区画も、まだ出来ていない数に入れる(撮影・飛行の待ちが、出来上がりを待つように)
            this.PendingCount=this.wanted.Count-built+this.building.Count;
            if(this.Forest){using(DetailsMarker.Auto()){this.UpdateForestDetails(ex,ey,ez);}}
        }
        // Step の中の内訳(2026-11-21、降りる区間で木の作成・破棄が重く、どこが重いかを分けるため)
        private static readonly Unity.Profiling.ProfilerMarker CollectMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.Collect");
        private static readonly Unity.Profiling.ProfilerMarker[] CreateMarkers=CreateMarkersByKind();
        private static Unity.Profiling.ProfilerMarker[] CreateMarkersByKind(){
            var kinds=(EarthScatterKind[])Enum.GetValues(typeof(EarthScatterKind));int count=0;foreach(var k in kinds){count=Math.Max(count,(int)k+1);}
            var markers=new Unity.Profiling.ProfilerMarker[count];
            for(int i=0;i<count;i++){markers[i]=new Unity.Profiling.ProfilerMarker("Earth.Scatter.Create."+(EarthScatterKind)i);}
            return markers;
        }
        // 区画を作る中の内訳(形を作る・置き物を作る・BRG に登録する)
        private static readonly Unity.Profiling.ProfilerMarker TileMeshMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.TileMesh");
        private static readonly Unity.Profiling.ProfilerMarker ToMeshMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.ToMesh");
        private static readonly Unity.Profiling.ProfilerMarker TreeMeshMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.TreeMesh");
        private static readonly Unity.Profiling.ProfilerMarker ObjectsMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.Objects");
        private static readonly Unity.Profiling.ProfilerMarker RegisterMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.Register");
        private static readonly Unity.Profiling.ProfilerMarker DetailsMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.Details");
        private static readonly Unity.Profiling.ProfilerMarker ReleaseMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.Release");
        private static readonly Unity.Profiling.ProfilerMarker FlushMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.Destroy");

        // カメラの速さ(m/s)。前のフレームとの差を、時間でなめらかにする。位置が跳んだ(止めた姿勢への移動など)ときは測り直す。
        private void UpdateSpeed(double ex,double ey,double ez){
            double now=Time.unscaledTimeAsDouble;
            if(!double.IsNaN(this.previousEyeTime)){
                double dt=now-this.previousEyeTime;
                double dx=ex-this.previousEyeX,dy=ey-this.previousEyeY,dz=ez-this.previousEyeZ;
                double distance=Math.Sqrt(dx*dx+dy*dy+dz*dz);
                if(dt>1e-4&&dt<0.5&&distance<2000){
                    this.velocityX=this.velocityX*0.8+dx/dt*0.2;this.velocityY=this.velocityY*0.8+dy/dt*0.2;this.velocityZ=this.velocityZ*0.8+dz/dt*0.2;
                }else{this.velocityX=this.velocityY=this.velocityZ=0;}
                this.SpeedMetersPerSecond=Math.Sqrt(this.velocityX*this.velocityX+this.velocityY*this.velocityY+this.velocityZ*this.velocityZ);
            }
            this.eyeX=ex;this.eyeY=ey;this.eyeZ=ez;
            this.previousEyeX=ex;this.previousEyeY=ey;this.previousEyeZ=ez;this.previousEyeTime=now;
        }

        // 森の木の細部の段を、目からの距離で選び直す(段が変わった木だけ、メッシュを差し替えて BRG に登録し直す)。
        private void UpdateForestDetails(double ex,double ey,double ez){
            this.UpdateForestBatchDetails(ex,ey,ez);
            foreach(Tile tile in this.tiles.Values){
                if(tile.Trees==null){continue;}
                foreach(ForestTree tree in tile.Trees){
                    int detail=ForestDetail(tree,ex,ey,ez,tree.Detail);
                    if(detail==tree.Detail){continue;}
                    Mesh next=this.forestLibrary.Mesh(tree.Kind,tree.Variant,detail,out Material[] materials);
                    Mesh current=tree.Filter.sharedMesh;
                    tree.Detail=detail;
                    // 材質(種類ごとに同じ)と submesh の並びは段で変わらないので、BRG には形の差し替えだけを知らせる。
                    // 登録を外してすぐ付け直すと、BRG はまだ常駐している物の再登録とみなし、Scene の全部を作り直す
                    // (2026-11-21、森の近くの 83 フレームで 45 回、1 回最大 211 ms)。
                    if(tree.Handle.IsValid&&current!=null&&current.subMeshCount==next.subMeshCount){
                        tree.Filter.sharedMesh=next;
                        RadialBatchRendererRegistry.MarkDirty(tree.Handle,RadialBatchDirtyFlags.MeshBinding);
                        continue;
                    }
                    if(tree.Handle.IsValid){RadialBatchRendererRegistry.Unregister(tree.Handle);}
                    tree.Filter.sharedMesh=next;
                    tree.Renderer.sharedMaterials=materials;
                    tree.Handle=RadialBatchRendererRegistry.Register(tree.Renderer);
                }
            }
        }

        private static float TreeJitter(double x,double z){
            double h=Math.Sin(x*12.9898+z*78.233)*43758.5453;
            return (float)((h-Math.Floor(h))*2.0-1.0);
        }

        // 細部の段。切り替え距離は、木ごとに ± DetailJitter ずらす(一斉に入れ替わらない)。今の段(current)から変えるには、
        // 切り替え距離を DetailHysteresis(m)の半分だけ越えるまで待つ(境目で行き来してもちらつかない)。current < 0 なら、ずれだけで決める(作るとき)。
        private static int ForestDetail(ForestTree tree,double ex,double ey,double ez,int current=-1){
            double dx=tree.X-ex,dy=tree.Y-ey,dz=tree.Z-ez;
            double distance=Math.Sqrt(dx*dx+dy*dy+dz*dz);
            double scale=1.0+DetailJitter*tree.Jitter;
            if(current<0){
                for(int i=0;i<ForestDetailDistances.Length;i++){if(distance<ForestDetailDistances[i]*scale){return i;}}
                return ForestDetailDistances.Length;
            }
            int detail=current;
            while(detail>0&&distance<ForestDetailDistances[detail-1]*scale-DetailHysteresis*0.5){detail--;}
            while(detail<ForestDetailDistances.Length&&distance>ForestDetailDistances[detail]*scale+DetailHysteresis*0.5){detail++;}
            return detail;
        }

        private void Fail(string reason){
            this.Status=reason;
            if(this.tiles.Count>0){this.ReleaseAll();}
        }

        /// <summary>区画の岩のうち、真下の点にいちばん近いものまでの、地表に沿った距離の下限(m)。</summary>
        private double TileDistance(long key,double ux,double uy,double uz){
            EarthGroundScatterModel.Center(key,out double cx,out double cy,out double cz);
            return Math.Max(0,this.model.SurfaceDistance(ux,uy,uz,cx,cy,cz)-this.model.TileHalfDiagonal);
        }

        // 範囲の円を、区画の半分の間隔の格子で調べ、当たった区画を集める(立方体の面の境をまたいでも、隣の面の区画を拾う)。
        private void CollectWanted(double ux,double uy,double uz){
            this.candidates.Clear();
            this.wanted.Clear();
            // 真下の点の接平面の 2 軸
            double ax=-uz,ay=0,az=ux;
            double length=Math.Sqrt(ax*ax+az*az);
            if(length<1e-9){ax=1;ay=0;az=0;}else{ax/=length;az/=length;}
            double bx=uy*az-uz*ay,by=uz*ax-ux*az,bz=ux*ay-uy*ax;
            double reach=this.CreateRange+this.lookaheadMeters+this.model.TileHalfDiagonal*2;
            double step=this.model.TileSize*0.5;
            int count=(int)Math.Ceiling(reach/step);
            double scale=1.0/EarthDefinition.RadiusMeters;
            for(int i=-count;i<=count;i++){
                for(int j=-count;j<=count;j++){
                    double s=i*step,t=j*step;
                    if(s*s+t*t>reach*reach){continue;}
                    double px=ux+(ax*s+bx*t)*scale,py=uy+(ay*s+by*t)*scale,pz=uz+(az*s+bz*t)*scale;
                    double pl=Math.Sqrt(px*px+py*py+pz*pz);
                    this.candidates.Add(EarthGroundScatterModel.KeyAt(px/pl,py/pl,pz/pl));
                }
            }
            // 進む向き(速さが 1 m/s 以上のとき)
            double speed=this.SpeedMetersPerSecond;
            double dirX=speed>1?this.velocityX/speed:0,dirY=speed>1?this.velocityY/speed:0,dirZ=speed>1?this.velocityZ/speed:0;
            foreach(long key in this.candidates){
                if(this.tiles.ContainsKey(key)||this.building.ContainsKey(key)){continue;}
                double distance=this.TileDistance(key,ux,uy,uz);
                double priority=distance;
                if(distance>this.CreateRange){
                    // 範囲の外は、進む向きの区画だけを先読みする(進む向きとの角度の cos が 0.3 より大きく、先読みの距離の内側)
                    if(this.lookaheadMeters<=0||distance>this.CreateRange+this.lookaheadMeters){continue;}
                    EarthGroundScatterModel.Center(key,out double cx,out double cy,out double cz);
                    double ox=cx-this.eyeX,oy=cy-this.eyeY,oz=cz-this.eyeZ;
                    double offsetLength=Math.Sqrt(ox*ox+oy*oy+oz*oz);
                    if(!(offsetLength>1e-6)||(ox*dirX+oy*dirY+oz*dirZ)/offsetLength<=0.3){continue;}
                }else if(this.lookaheadMeters>0){
                    // 範囲の中も、進む向きの区画を先に作る(距離 − 先読みの距離 × 進む向きとの cos)
                    EarthGroundScatterModel.Center(key,out double cx,out double cy,out double cz);
                    double ox=cx-this.eyeX,oy=cy-this.eyeY,oz=cz-this.eyeZ;
                    double offsetLength=Math.Sqrt(ox*ox+oy*oy+oz*oz);
                    if(offsetLength>1e-6){priority-=this.lookaheadMeters*Math.Max(0,(ox*dirX+oy*dirY+oz*dirZ)/offsetLength);}
                }
                this.wanted.Add((priority,key));
            }
            this.wanted.Sort((a,b)=>a.Distance.CompareTo(b.Distance));
        }

        /// <summary>地球の中心から見たカメラの位置(m、天体座標)。Logical の差を固定小数点で引いてから double にする。</summary>
        private bool TryViewer(out double x,out double y,out double z){
            x=y=z=0;
            if(this.pose==null){this.pose=this.GetComponent<L.Transform>();}
            if(this.pose==null||!this.pose.TryGetWorld(out L.Position3 center,out L.Quaternion _,out L.Scalar _)){return false;}
            Camera camera=this.Viewer;
            if(camera==null||!EarthSkyRenderer.TryGetEye(camera,out L.Position3 eye)||!L.Position3.TryDifference(in eye,in center,out L.Vector3 delta)){return false;}
            if(!delta.X.TryToDouble(out double wx)||!delta.Y.TryToDouble(out double wy)||!delta.Z.TryToDouble(out double wz)){return false;}
            Matrix4x4 m=Matrix4x4.Rotate(Quaternion.Inverse(this.transform.rotation));
            x=m.m00*wx+m.m01*wy+m.m02*wz;y=m.m10*wx+m.m11*wy+m.m12*wz;z=m.m20*wx+m.m21*wy+m.m22*wz;
            return x*x+y*y+z*z>0;
        }

        /// <summary>
        /// 岩の区画: 置き場所(区画の向きと岩の一覧。地面の高さを読む)だけを主スレッドで決め、形づくりは別のスレッドへ渡す。
        /// 出来上がった区画は <see cref="FinishRockBuilds"/> が次のフレーム以降に置く。岩は範囲の端で縮めて消すので、1〜2 フレーム遅れても見えない。
        /// </summary>
        private void StartRockBuild(long key){
            EarthGroundScatterModel.Frame frame=this.model.FrameOf(key);
            // 岩の一覧と形の入れ物は、置き場から借りて、区画を置いた後に返す(作業中に捨てた区画の分は返さない。別のスレッドがまだ使っているかもしれないため)
            List<EarthGroundScatterModel.Rock> rocks=this.rockListPool.Count>0?this.rockListPool.Pop():new List<EarthGroundScatterModel.Rock>();
            EarthGroundScatterModel.MeshData reuse=this.meshDataPool.Count>0?this.meshDataPool.Pop():new EarthGroundScatterModel.MeshData();
            using(TileMeshMarker.Auto()){this.model.Rocks(key,rocks);}
            var task=System.Threading.Tasks.Task.Run(()=>EarthGroundScatterModel.BuildRockMesh(frame,rocks,reuse));
            this.building.Add(key,new PendingRocks{Task=task,Frame=frame,Rocks=rocks});
        }

        /// <summary>形が出来上がった岩の区画を置く。形づくりで起きた例外は、ここで主スレッドへ投げ直す(握りつぶさない)。</summary>
        private void FinishRockBuilds(){
            if(this.building.Count==0){return;}
            this.finished.Clear();
            foreach(KeyValuePair<long,PendingRocks> pair in this.building){if(pair.Value.Task.IsCompleted){this.finished.Add(pair.Key);}}
            foreach(long key in this.finished){
                PendingRocks pending=this.building[key];
                this.building.Remove(key);
                EarthGroundScatterModel.MeshData data=pending.Task.GetAwaiter().GetResult();
                using(CreateMarkers[(int)this.kind].Auto()){this.CreateTile(key,data,pending.Frame,System.Diagnostics.Stopwatch.StartNew());}
                // Mesh へ写したので、入れ物と一覧を置き場へ返す
                this.meshDataPool.Push(data);this.rockListPool.Push(pending.Rocks);
            }
        }

        private void Create(long key){
            if(this.Forest){this.CreateForest(key);return;}
            var watch=System.Diagnostics.Stopwatch.StartNew();
            EarthGroundScatterModel.Frame frame;
            EarthGroundScatterModel.MeshData data;
            using(TileMeshMarker.Auto()){
                data=this.ForestFar
                    ?this.model.BuildImpostorTile(key,this.speciesHeights,this.impostors.Bounds,out frame,Application.isPlaying?Time.timeSinceLevelLoad:-1.0e4f,this.syncMeshData)
                    :this.model.BuildTile(key,out frame);
            }
            this.CreateTile(key,data,frame,watch);
        }

        // 組み立てたメッシュの中身から、区画の置き物を作って BRG に登録する。
        private void CreateTile(long key,EarthGroundScatterModel.MeshData data,EarthGroundScatterModel.Frame frame,System.Diagnostics.Stopwatch watch){
            Mesh mesh;string prefix=this.kind.ToString();
            using(ToMeshMarker.Auto()){mesh=data.ToMesh("Earth"+prefix+key);}
            ObjectsMarker.Begin();
            GameObject owner;L.Transform tilePose;MeshFilter filter;MeshRenderer renderer;
            if(this.tileOwnerPool.Count>0){
                // 取っておいた区画の置き物を使い回す(作り直さない。親はもとから this.transform)
                var reused=this.tileOwnerPool.Pop();owner=reused.Owner;tilePose=reused.Pose;filter=reused.Filter;renderer=reused.Renderer;
                renderer.enabled=true;this.TilesReused++;
            }else{
                owner=new GameObject(prefix+key){hideFlags=HideFlags.DontSave};
                // Logical Transform は SetParent より先に付ける(祖先の検査のため)。
                tilePose=owner.AddComponent<L.Transform>();
                owner.transform.SetParent(this.transform,false);
                filter=owner.AddComponent<MeshFilter>();renderer=owner.AddComponent<MeshRenderer>();
                this.TilesCreated++;
            }
            if(!L.Scalar.TryFromDouble(frame.X,out L.Scalar px)||!L.Scalar.TryFromDouble(frame.Y,out L.Scalar py)||!L.Scalar.TryFromDouble(frame.Z,out L.Scalar pz)||
               !L.Quaternion.TryFromFloat4(frame.Rotation.x,frame.Rotation.y,frame.Rotation.z,frame.Rotation.w,out L.Quaternion rotation)){
                ObjectsMarker.End();
                DestroyNow(owner);DestroyNow(mesh);
                throw new ArithmeticException("岩の区画の置き方を Logical へ変換できません: "+key);
            }
            tilePose.LocalPosition=new L.Vector3(in px,in py,in pz);
            tilePose.LocalRotation=rotation;
            tilePose.SyncUnityTransform();
            filter.sharedMesh=mesh;
            // 影の材質が無ければ影の部分を描かない(岩の材質で描かれないように)
            if(mesh.subMeshCount>1&&this.shadowMaterial==null){mesh.subMeshCount=1;}
            if(mesh.subMeshCount>1&&this.shadowMaterial!=null){renderer.sharedMaterials=new[]{this.material,this.shadowMaterial};}
            else{renderer.sharedMaterial=this.material;}
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            ObjectsMarker.End();
            var tile=new Tile{Owner=owner,Mesh=mesh,Renderer=renderer,Rocks=data.RockCount};
            if(mesh.vertexCount>0){using(RegisterMarker.Auto()){tile.Handle=RadialBatchRendererRegistry.Register(renderer);}}
            else{renderer.enabled=false;}
            this.tiles.Add(key,tile);
            this.VertexCount+=mesh.vertexCount;
            this.RockCount+=data.RockCount;
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        // 森の区画: 区画を Logical の子として置き、その子に木を 1 本ずつ置く(Logical の位置・向き・大きさ)。
        // 木のメッシュは種類・種・細部の段ごとに共有するので、BRG が同じ形の木をまとめて描く(インスタンシング)。
        private void CreateForest(long key){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            EarthGroundScatterModel.Frame frame=this.model.FrameOf(key);
            GameObject owner=CreateLogicalChild(this.transform,"Forest"+key,frame.X,frame.Y,frame.Z,frame.Rotation,1.0);
            var tile=new Tile{Owner=owner,Trees=new List<ForestTree>()};
            this.TryViewer(out double ex,out double ey,out double ez);
            if(this.speciesHeights==null||this.speciesHeights.Length<this.forestSpecies.Length){this.speciesHeights=this.forestLibrary.SpeciesHeights();}
            this.model.Trees(key,this.forestTreeScratch);
            // 木の影(EarthForestShadow。木 1 本に四角形 1 つ)。影の材質が無ければ作らない。
            EarthGroundScatterModel.MeshData shadows=this.shadowMaterial!=null?this.syncMeshData:null;
            shadows?.Clear();
            // まとめ描き: 木ごとの GameObject と BRG の登録を作らず、区画の一覧にする(EarthGroundScatter.ForestBatch.cs)。木の影と下草は今までどおり。
            bool batched=this.CanBatchForest();
            if(batched){
                ObjectsMarker.Begin();
                this.CreateForestBatch(key,owner,frame,ex,ey,ez,shadows);
                ObjectsMarker.End();
            }
            foreach(EarthGroundScatterModel.Rock tree in batched?EmptyTrees:this.forestTreeScratch){
                // 遠くの木の絵と同じ選び方(同じ場所に同じ木)
                EarthForestLibrary.Pick(in tree,this.speciesHeights,out int kind,out int variant,out double scale);
                Vector3 local=frame.Local(tree.X,tree.Y,tree.Z);
                Quaternion yaw=Quaternion.AngleAxis(tree.Yaw*Mathf.Rad2Deg,Vector3.up);
                ObjectsMarker.Begin();
                ForestTree forestTree;
                if(this.treePool.Count>0){
                    // 取っておいた木を、この区画の子として置き直す(作り直さない)
                    forestTree=this.treePool.Pop();
                    PlaceLogicalChild(forestTree.Owner,owner.transform,"Tree",local.x,local.y,local.z,yaw,scale);
                    forestTree.Renderer.enabled=true;
                    this.TreesReused++;
                }else{
                    GameObject treeObject=CreateLogicalChild(owner.transform,"Tree",local.x,local.y,local.z,yaw,scale,true);
                    forestTree=new ForestTree{Owner=treeObject,Filter=treeObject.AddComponent<MeshFilter>(),Renderer=treeObject.AddComponent<MeshRenderer>()};
                    this.TreesCreated++;
                }
                forestTree.Handle=default;forestTree.Kind=kind;forestTree.Variant=variant;forestTree.X=tree.X;forestTree.Y=tree.Y;forestTree.Z=tree.Z;
                forestTree.Jitter=TreeJitter(tree.X,tree.Z);
                forestTree.Detail=ForestDetail(forestTree,ex,ey,ez);
                ObjectsMarker.End();
                Mesh treeMesh;Material[] materials;
                using(TreeMeshMarker.Auto()){treeMesh=this.forestLibrary.Mesh(kind,variant,forestTree.Detail,out materials);}
                forestTree.Filter.sharedMesh=treeMesh;
                forestTree.Renderer.sharedMaterials=materials;
                forestTree.Renderer.shadowCastingMode=ShadowCastingMode.Off;
                forestTree.Renderer.receiveShadows=false;
                using(RegisterMarker.Auto()){forestTree.Handle=RadialBatchRendererRegistry.Register(forestTree.Renderer);}
                tile.Trees.Add(forestTree);
                if(shadows!=null){EarthForestShadow.Add(shadows,local,treeMesh,(float)scale);}
            }
            // 影は区画の置き物に、影だけのメッシュとして付ける(片付けるときは区画のメッシュと同じく、登録を解いて破棄する)
            if(shadows!=null&&shadows.RockCount>0){
                Mesh shadowMesh;
                using(ToMeshMarker.Auto()){shadowMesh=shadows.ToMesh("EarthForestShadow"+key);}
                owner.AddComponent<MeshFilter>().sharedMesh=shadowMesh;
                var shadowRenderer=owner.AddComponent<MeshRenderer>();
                shadowRenderer.sharedMaterial=this.shadowMaterial;
                shadowRenderer.shadowCastingMode=ShadowCastingMode.Off;
                shadowRenderer.receiveShadows=false;
                tile.Mesh=shadowMesh;tile.Renderer=shadowRenderer;
                using(RegisterMarker.Auto()){tile.Handle=RadialBatchRendererRegistry.Register(shadowRenderer);}
                this.VertexCount+=shadowMesh.vertexCount;
            }
            using(UndergrowthMarker.Auto()){this.CreateUndergrowth(key,frame,owner,tile);}
            this.tiles.Add(key,tile);
            int treeCount=batched&&this.forestBatches.TryGetValue(key,out ForestBatch made)?made.Trees.Count:tile.Trees.Count;
            tile.BatchedTrees=batched?treeCount:0;
            this.RockCount+=treeCount;
            this.ForestTreeCount+=treeCount;
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        private static readonly List<EarthGroundScatterModel.Rock> EmptyTrees=new List<EarthGroundScatterModel.Rock>();
        private static readonly Unity.Profiling.ProfilerMarker UndergrowthMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.Undergrowth");

        // 森の区画の下草(シダ)。区画の子に、区画と同じ置き方(局所の原点・回転なし)の置き物を 1 つ作り、下草のメッシュを付ける。
        // 材質は、トウヒの小枝の材質(BRG の sidecar の生成へは、森の木の材質として知らせてある)。
        private void CreateUndergrowth(long key,EarthGroundScatterModel.Frame frame,GameObject owner,Tile tile){
            EarthForestUndergrowth.Build(this.model,key,frame,this.forestTreeScratch,EarthDefinition.RadiusMeters,this.coverData);
            if(this.coverData.Clumps==0){return;}
            this.forestLibrary.Mesh((int)EarthForestLibrary.Kind.Spruce,0,EarthForestLibrary.Details.Length-1,out Material[] spruce);
            Mesh mesh;
            using(ToMeshMarker.Auto()){mesh=this.coverData.ToMesh("EarthForestUndergrowth"+key);}
            GameObject cover=CreateLogicalChild(owner.transform,"Undergrowth",0,0,0,Quaternion.identity,1.0,true);
            cover.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=cover.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=spruce[1];
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            tile.CoverMesh=mesh;tile.CoverRenderer=renderer;
            using(RegisterMarker.Auto()){tile.CoverHandle=RadialBatchRendererRegistry.Register(renderer);}
            this.VertexCount+=mesh.vertexCount;
        }

        // Logical の子を作る。local = true なら、位置・向き・大きさは親(区画)の局所。false なら位置は天体座標(地球の中心から、m)。
        private static GameObject CreateLogicalChild(Transform parent,string name,double x,double y,double z,Quaternion rotation,double scale,bool local=false){
            var owner=new GameObject(name){hideFlags=HideFlags.DontSave};
            // Logical Transform は SetParent より先に付ける(祖先の検査のため)。
            owner.AddComponent<L.Transform>();
            PlaceLogicalChild(owner,parent,name,x,y,z,rotation,scale);
            return owner;
        }

        // Logical Transform を持つ置き物を parent の子にして、局所の位置・向き・大きさを置く(作るときと、使い回すときで同じ手順)。
        private static void PlaceLogicalChild(GameObject owner,Transform parent,string name,double x,double y,double z,Quaternion rotation,double scale){
            var pose=owner.GetComponent<L.Transform>();
            owner.transform.SetParent(parent,false);
            if(!L.Scalar.TryFromDouble(x,out L.Scalar px)||!L.Scalar.TryFromDouble(y,out L.Scalar py)||!L.Scalar.TryFromDouble(z,out L.Scalar pz)||
               !L.Scalar.TryFromDouble(scale,out L.Scalar s)||
               !L.Quaternion.TryFromFloat4(rotation.x,rotation.y,rotation.z,rotation.w,out L.Quaternion logicalRotation)){
                DestroyNow(owner);
                throw new ArithmeticException("森の置き方を Logical へ変換できません: "+name);
            }
            pose.LocalPosition=new L.Vector3(in px,in py,in pz);
            pose.LocalRotation=logicalRotation;
            pose.LocalScale=new L.Vector3(in s,in s,in s);
            pose.SyncUnityTransform();
        }

        private void Release(long key){
            // 形を作っている最中なら、出来上がっても使わない(作業はそのまま終わらせて捨てる)
            if(this.building.Remove(key)){return;}
            if(!this.tiles.TryGetValue(key,out Tile tile)){return;}
            this.tiles.Remove(key);
            if(tile.Trees!=null){
                foreach(ForestTree tree in tile.Trees){
                    if(tree.Handle.IsValid){RadialBatchRendererRegistry.Unregister(tree.Handle);}
                    if(tree.Renderer!=null){tree.Renderer.enabled=false;}
                }
                this.ForestTreeCount-=tile.Trees.Count;
            }
            if(tile.BatchedTrees>0){this.ForestTreeCount-=tile.BatchedTrees;}
            this.ReleaseForestBatch(key);
            // 下草: 登録を解いて描画を止め、メッシュは区画と同じく数フレーム後に破棄する(置き物は区画の子なので、区画と一緒に破棄される)
            if(tile.CoverHandle.IsValid){RadialBatchRendererRegistry.Unregister(tile.CoverHandle);}
            if(tile.CoverRenderer!=null){tile.CoverRenderer.enabled=false;}
            if(tile.CoverMesh!=null){
                this.VertexCount-=tile.CoverMesh.vertexCount;
                this.deferred.Enqueue((this.frame+DeferredDestructionFrames,null,tile.CoverMesh,null));
            }
            if(tile.Handle.IsValid){RadialBatchRendererRegistry.Unregister(tile.Handle);}
            if(tile.Mesh!=null){this.VertexCount-=tile.Mesh.vertexCount;}
            this.RockCount-=tile.Rocks;
            if(tile.Renderer!=null){tile.Renderer.enabled=false;}
            this.deferred.Enqueue((this.frame+DeferredDestructionFrames,tile.Owner,tile.Mesh,tile.Trees));
        }

        private void ReleaseAll(){
            this.building.Clear();
            foreach(long key in new List<long>(this.tiles.Keys)){this.Release(key);}
        }

        private void Flush(bool force){
            while(this.deferred.Count>0&&(force||this.deferred.Peek().Frame<=this.frame)){
                var pending=this.deferred.Dequeue();
                // 壊す前に、木を区画から外して置き場へ取っておく(BRG から外して 30 フレーム経っている)。全部を片付けるときは取っておかない。
                if(!force&&pending.Trees!=null&&pending.Owner!=null){
                    foreach(ForestTree tree in pending.Trees){
                        if(this.treePool.Count>=MaximumPooledTrees||tree.Owner==null||tree.Renderer==null){continue;}
                        tree.Owner.transform.SetParent(this.transform,false);
                        this.treePool.Push(tree);
                    }
                }
                // 森でない区画の置き物(GameObject と部品)は、壊さずに取っておいて次の区画で使い回す(メッシュは区画ごとなので壊す)
                if(!force&&pending.Trees==null&&pending.Owner!=null&&this.tileOwnerPool.Count<MaximumPooledTileOwners&&
                   pending.Owner.TryGetComponent(out L.Transform pose)&&pending.Owner.TryGetComponent(out MeshFilter filter)&&pending.Owner.TryGetComponent(out MeshRenderer renderer)){
                    filter.sharedMesh=null;
                    this.tileOwnerPool.Push((pending.Owner,pose,filter,renderer));
                    DestroyNow(pending.Mesh);
                    continue;
                }
                DestroyNow(pending.Owner);
                DestroyNow(pending.Mesh);
            }
        }

        private static void DestroyNow(UnityEngine.Object target){
            if(target==null){return;}
            if(Application.isPlaying){Destroy(target);}else{DestroyImmediate(target);}
        }
    }
}
