using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>
    /// 球の地形を、cube-sphere の Cell ごとの instance として VG のメッシュ経路で描く共通部分(派生は <see cref="PlanetHeightTerrainSource"/>)。惑星の中心はこの GameObject の原点。
    /// Cell の選択は <see cref="PlanetCellSelector"/>、頂点の生成は派生クラスが CPU で行い、Cell の頂点の pool(<see cref="VirtualGeometryClusterSource"/>)の slot へ書く。
    /// Cell と pool の slot の対応を持ち、pool が足りないときは使っていない Cell を下(葉)から退避する。
    /// 頂点は Cell の原点(Cell の中心の方向の地表の高さの点、惑星のローカル座標。<see cref="PlanetCellFrame.Origin"/>)からの相対位置で持ち、Cell ごとに draw する。
    /// 惑星を置く空間は <see cref="IPlanetPlacement"/> が決める(OnEnable の時に同じ GameObject にある実装。無い、または無効なら Unity の world 空間)。
    /// Cell の原点と GPU に渡す値は Logical 精度で求める(<see cref="PlanetCellFrame"/>)。頂点の誤差は惑星の大きさではなく Cell の大きさに比例する。
    /// </summary>
    [ExecuteAlways]
    public abstract partial class PlanetLayerSource:VirtualGeometryClusterSource,IPlanetCellResidency,IVirtualGeometryDrawableProvider,PlanetCellDrawSet.IOwner,global::Omni.Logical.INavigationBoundsSource,global::Omni.Logical.ISolidVolumeSource{
        public const int CellQuads=64;
        public const int ClusterQuads=8;
        /// <summary>選択・pool・生成で共通の格子。既存Layerは64、CPU高さの地形だけ移行時に変更できる。</summary>
        protected virtual int GeometryGridQuads=>CellQuads;
        /// <summary>選べる最大の階層。Cell の中心の値を Logical で正確に作れる範囲(<see cref="PlanetCellFrame.MaximumLevel"/>)。</summary>
        public const int GpuMaximumLevel=PlanetCellFrame.MaximumLevel;

        [SerializeField,Min(0.1f)] private float targetPixels=2;
        [SerializeField,Range(0,0.5f)] private float hysteresis=0.1f;
        [SerializeField,Range(0,GpuMaximumLevel)] private int maximumLevel=16;
        [SerializeField,Min(0)] private float skirtQuads=2;
        [SerializeField] private bool horizonCulling=true;

        [SerializeField] private PlanetErrorMetric errorMetric=PlanetErrorMetric.ProjectedArea;
        [SerializeField,Range(0.01f,1f)] private float minimumGrazingSine=0.1f;

        /// <summary>Cell の細かさを決める誤差の定義(E1 / E2。既定は E2 = <see cref="PlanetErrorMetric.ProjectedArea"/>。<c>DevelopmentDocs/Plans/VirtualGeometryNaniteMigration.md</c>)。起動引数 <c>-vgErrorMetric quad|area</c> が優先する(検証用)。</summary>
        public PlanetErrorMetric ErrorMetric{get=>this.errorMetric;set{this.errorMetric=value;if(this.selector!=null){this.selector.ErrorMetric=this.ResolveErrorMetric();}}}

        private PlanetErrorMetric ResolveErrorMetric(){
            string[] arguments=Environment.GetCommandLineArgs();
            for(int i=0;i+1<arguments.Length;i++){
                if(arguments[i]!="-vgErrorMetric"){continue;}
                if(arguments[i+1]=="area"){return PlanetErrorMetric.ProjectedArea;}
                if(arguments[i+1]=="quad"){return PlanetErrorMetric.QuadSize;}
            }
            return this.errorMetric;
        }

        private PlanetCellSelector selector;
        private readonly Dictionary<PlanetCellKey,int> slotByKey=new Dictionary<PlanetCellKey,int>();
        private PlanetCellKey[] keyBySlot;
        private bool[] used;
        private int[] touchedFrame;
        // 生成した頂点から求めた実際の bounds(Cell の原点からの中心 xyz、半径 w)。slot を別の Cell に使い直すと version が変わり、古い readback を捨てる。
        private Vector4[] actualBounds;
        private bool[] actualValid;
        private int[] slotVersion;
        // slot の version を世代をまたいで一意にする(OnEnable で作り直しても戻さない)。作り直しの前に発行した readback が、新しい世代の同じ slot の bounds として採用されない。
        private int versionCounter;
        // slot の Cell の中心の値(原点は惑星のローカル座標、Logical 精度)。頂点は原点からの相対位置。
        private PlanetCellFrame[] cellFrames;
        private LogicalVector3 referencePoint;
        private bool hasReference;
        private static readonly int PlanetCellUpId=Shader.PropertyToID("_PlanetCellUp");
        private static readonly int PlanetCellQuadId=Shader.PropertyToID("_PlanetCellQuad");
        private static readonly int PlanetCellRefId=Shader.PropertyToID("_PlanetCellRef");
        private IPlanetPlacement placement;
        /// <summary>Unity の world 空間の既定の配置(<see cref="StandardPlanetPlacement"/>)を使っているか(診断用。OnEnable の時に決まる)。</summary>
        public bool UsesStandardPlacement=>this.placement==null;
        private readonly StandardPlanetPlacement standardPlacement=new StandardPlanetPlacement();
        private PlanetCellDrawSet drawSet;
        private VirtualGeometryGpuPage dynamicPage;
        private Material resolvedMaterial;
        private int resolvedPass=-1;
        private readonly Dictionary<PlanetCellKey,float> requests=new Dictionary<PlanetCellKey,float>();
        private readonly List<KeyValuePair<PlanetCellKey,float>> requestOrder=new List<KeyValuePair<PlanetCellKey,float>>();
        private readonly List<PlanetCellKey> output=new List<PlanetCellKey>();
        private readonly List<PlanetContactRegion> contactRegions=new List<PlanetContactRegion>();
        private readonly HashSet<PlanetCellKey> pinned=new HashSet<PlanetCellKey>();
        private readonly HashSet<PlanetCellKey> pinnedPath=new HashSet<PlanetCellKey>();

        /// <summary>惑星の半径 R(高さ 0 の球面。Cell の原点はこの球面から <see cref="PlanetCellFrame.HeightShift"/> だけ持ち上げた点)。</summary>
        public abstract float Radius{get;}
        /// <summary>頂点が半径 R から離れうる最大の距離(選択の bounds に含める)。</summary>
        protected abstract float SelectionAmplitude{get;}

        /// <summary>
        /// Scene View の接近・飛行の基準になる大きさ(Renderer を持たないので宣言する)。既定は、この GameObject の原点を中心にした
        /// 半径 R+振幅の球を包む立方体。形が違う派生クラスは上書きする。
        /// </summary>
        /// <summary>確実に地面の下の球(平均の半径から地形の振れ幅を引いた 99%)。カメラが惑星の中にあることを Editor が知らせるのに使う。</summary>
        public virtual bool TryGetSolidLocalSphere(out Vector3 center,out float innerRadius){
            center=Vector3.zero;innerRadius=(this.Radius-this.SelectionAmplitude)*0.99f;
            return innerRadius>0f&&!float.IsNaN(innerRadius)&&!float.IsInfinity(innerRadius);
        }

        public virtual bool TryGetNavigationLocalBounds(out Bounds localBounds){
            float size=(this.Radius+this.SelectionAmplitude)*2f;
            localBounds=new Bounds(Vector3.zero,new Vector3(size,size,size));
            return size>0f&&!float.IsNaN(size)&&!float.IsInfinity(size);
        }

        public float TargetPixels{get=>this.targetPixels;set{this.targetPixels=value;if(this.selector!=null){this.selector.TargetPixels=this.EffectiveTargetPixels;}this.drawSet?.Invalidate();}}
        private float proceduralSourceMeters;
        /// <summary>元標高画素の間隔。0は手続き細部分割を使わない。</summary>
        public float ProceduralSourceMeters{get=>this.proceduralSourceMeters;set{this.proceduralSourceMeters=Mathf.Max(0,value);if(this.selector!=null)this.selector.ProceduralSourceMeters=this.proceduralSourceMeters;this.drawSet?.Invalidate();}}
        public int MaximumLevel=>this.maximumLevel;
        public PlanetCellSelector Selector=>this.selector;
        /// <summary>直近の選択で選んだ Cell(まだ描けない Cell を含む。描いた数は <see cref="LastDrawnCells"/>)。</summary>
        public IReadOnlyList<PlanetCellKey> LastSelected=>this.output;
        /// <summary>指定Cameraの直近の選択。別のScene Viewの選択をGame Viewの観測へ混ぜない。</summary>
        public IReadOnlyList<PlanetCellKey> SelectedForCamera(Camera camera){
            return this.drawSet!=null&&camera!=null&&this.drawSet.TryGetExisting(camera,out var state)?state.Output:Array.Empty<PlanetCellKey>();
        }
        /// <summary>直近の選択で選んだ Cell のうち、最も深い階層(選んだ Cell が無ければ −1)。カメラが近づいたとき、細かい Cell が追いついたかの判定に使う(毎 frame 呼べる)。</summary>
        public int DeepestSelectedLevel{
            get{
                int deepest=-1;
                for(int i=0;i<this.output.Count;i++){
                    int level=this.output[i].Level;
                    if(level>deepest){deepest=level;}
                }
                return deepest;
            }
        }
        public int UsedSlots=>this.slotByKey.Count;
        /// <summary>slot が足りず、退避できる Cell も無かったために生成できなかった要求の累計。</summary>
        /// <summary>
        /// 1 回の選択で選ぶ Cell の数の上限を、pool の slot 数のこの割合にする。選ぶ Cell（葉）のほか、その親（細分化の途中）と、生成中の子が pool に要る
        /// （resident は葉の約 1.4 倍に生成中の分）ので、半分未満にする。バランス補正の 1.25 倍を含めても pool の約 0.4 倍の葉に収める。pool が小さい WebGPU（935）で、必要な Cell の集合が pool を超えて固まるのを避ける。
        /// </summary>
        public const float SelectedCellBudgetFraction=0.2f;
        private float selectedBudgetFraction=SelectedCellBudgetFraction;
        /// <summary>
        /// 1 回の選択で選ぶ Cell の数の上限（pool の slot 数に対する割合）。既定は <see cref="SelectedCellBudgetFraction"/>。視錐台で絞れない camera（Radial で eye が warp の中心に無い俯瞰）は
        /// 全方向の Cell を選ぶので、上限に達して近くの Cell が粗いままになることがある。その Layer は、pool に余裕のある範囲で上げる。
        /// </summary>
        public float SelectedBudgetFraction{
            get=>this.selectedBudgetFraction;
            set{
                this.selectedBudgetFraction=Mathf.Clamp(value,0.01f,0.9f);
                this.ApplySelectionBudget();
            }
        }

        /// <summary>
        /// 選択の上限(pool の slot 数 × <see cref="SelectedBudgetFraction"/>)を選択に渡し、描画の共有 buffer の容量をそれに合わせて広げる(<see cref="PlanetCellDrawBudget"/>)。
        /// 容量が機器の上限に収まらないときは、選択の上限を下げる(粗い親を描き続ける)。容量を超えた cluster は黙って捨てられ画面に穴が開くので、選択の上限だけを上げない。
        /// </summary>
        private void ApplySelectionBudget(){
            if(this.selector==null){return;}
            int wanted=Mathf.Max(16,(int)(this.PoolCapacity*this.selectedBudgetFraction));
            this.selector.MaximumSelectedCells=PlanetCellDrawBudget.Apply(this,wanted,this.dynamicPage,this.pinned.Count,this.Layout);
        }

        /// <summary>
        /// true の間、数 frame ごとに、描画の共有 buffer が溢れて描けなかった cluster の数(穴になる。0 が正常)を GPU から非同期に読み戻して <see cref="DroppedClusters"/> に書き、あれば警告する。
        /// 既定は Editor だけ(Player では読み戻さない)。
        /// </summary>
        public bool CollectDrawDiagnostics{get;set;}
        /// <summary>直近の読み戻しで、描画の共有 buffer の容量を超えて描かなかった cluster の数(穴になる。0 が正常)。<see cref="CollectDrawDiagnostics"/> が true のときだけ更新する。</summary>
        public long DroppedClusters{get;private set;}
        /// <summary>直近の読み戻しの、1 パス目で描こうとした index の数と、描画の共有 buffer の容量(index の数)。</summary>
        public long DemandedIndices{get;private set;}
        public int VisibleIndexCapacityForDiagnostics{get;private set;}
        /// <summary>読み戻しで、容量を超えた cluster を見つけた回数(0 が正常)。</summary>
        public int DrawOverflowReports{get;private set;}
        private bool drawDiagnosticsInFlight;
        private int lastDrawDiagnosticsFrame=-1000;
        private float lastOverflowWarning=-100f;
        public int StarvedRequests{get;private set;}
        public int Evictions{get;private set;}
        /// <summary>生成した頂点に NaN または inf があり、実際の bounds を使わなかった Cell の累計(0 が正常)。</summary>
        public int InvalidBounds{get;private set;}
        /// <summary>直近の draw の選択で、Cell の選択(<see cref="PlanetCellSelector.Select"/>)、要求の割り当て、draw の準備にかかった CPU 時間(ミリ秒、診断用)。</summary>
        public float LastSelectMilliseconds{get;private set;}
        public float LastFlushMilliseconds{get;private set;}
        public float LastPrepareMilliseconds{get;private set;}
        /// <summary>draw の準備のうち、配置(<see cref="IPlanetPlacement.Describe"/>)と、Cell ごとの値(<see cref="WriteCellProperties"/>)の分(ミリ秒、診断用)。</summary>
        public float LastDescribeMilliseconds{get;private set;}
        public float LastPropertiesMilliseconds{get;private set;}
        /// <summary>直近の draw の選択で、選んだ Cell のうち、slot が使えなかった数と、配置が描けなかった数(診断用。どちらも 0 が正常)。</summary>
        public int LastNotReadyCells{get;private set;}
        public int LastDescribeFailedCells{get;private set;}
        /// <summary>直近の draw の選択で、draw にした Cell の数(診断用)。</summary>
        public int LastDrawnCells{get;private set;}
        private Camera lastGameCamera;
        /// <summary>
        /// 最後に収集した Game Camera(Editor の Scene ビューや Preview ではない描画 Camera)の、描いた Cell の数・まだ描けなかった数・選んだ Cell の最も深い階層(選んだ Cell が無ければ -1)。
        /// <see cref="LastDrawnCells"/> / <see cref="LastNotReadyCells"/> / <see cref="LastSelected"/> は、最後に収集した「どの Camera でも」の値で、Scene ビューが描画すると、その Scene ビューの選択
        /// (遠くなら根の Cell だけ、または 0)に変わる。「落ち着いたか」の判定のような、Game Camera の状態を知りたい読み取りは、こちらを使う。Game Camera がまだ収集していなければ false。
        /// </summary>
        public bool TryGetGameCameraStats(out int drawnCells,out int notReadyCells,out int deepestLevel){
            drawnCells=0;notReadyCells=0;deepestLevel=-1;
            Camera camera=this.lastGameCamera;
            if(camera==null||this.drawSet==null||!this.drawSet.TryGetExisting(camera,out PlanetCellDrawSet.CameraState state)){return false;}
            drawnCells=state.DrawnCells;notReadyCells=state.NotReadyCells;
            for(int i=0;i<state.Output.Count;i++){int level=state.Output[i].Level;if(level>deepestLevel){deepestLevel=level;}}
            return true;
        }
        /// <summary>直近の選択の診断: 射影の倍率（画面の高さ ÷ 2 tan(視野角 ÷ 2)）と、選んだ Cell の階層ごとの数（"階層:数" をコンマで）。</summary>
        public float LastProjectionScale{get;private set;}
        /// <summary>直近の選択の、階層ごとの数（"階層:数" をコンマで。呼んだ時点の選択結果から数える）。</summary>
        public string DescribeSelectedLevels(){
            var levels=new System.Collections.Generic.SortedDictionary<int,int>();
            for(int i=0;i<this.output.Count;i++){levels.TryGetValue(this.output[i].Level,out int count);levels[this.output[i].Level]=count+1;}
            var text=new System.Text.StringBuilder();
            foreach(var pair in levels){if(text.Length>0){text.Append(',');}text.Append(pair.Key).Append(':').Append(pair.Value);}
            return text.ToString();
        }
        /// <summary>直近の選択の frame 番号（選択が毎 frame 走っているかの診断用）。</summary>
        public int LastSelectFrame{get;private set;}
        /// <summary>true の間、camera ごとの直近の選択の要約（選んだ数、描いた数、まだ描けない数、階層ごとの数）を <see cref="CameraDiagnostics"/> に書く（診断用。文字列を作るので既定は false）。</summary>
        public bool CollectCameraDiagnostics{get;set;}
        private readonly Dictionary<string,string> cameraDiagnostics=new Dictionary<string,string>();
        public IReadOnlyDictionary<string,string> CameraDiagnostics=>this.cameraDiagnostics;

        /// <summary>選択の設定を変える。有効なまま変えた場合は無効化して作り直す。</summary>
        protected void ConfigureSelection(int maximumLevel,float targetPixels){
            this.maximumLevel=Mathf.Clamp(maximumLevel,0,GpuMaximumLevel);this.targetPixels=targetPixels;
        }

        /// <summary>有効なら無効化して作り直す(形の設定を変えたとき)。</summary>
        protected void Rebuild(){
            if(this.isActiveAndEnabled){this.OnDisable();this.OnEnable();}
        }

        protected override VirtualGeometryGridLayout CreateLayout(){
            return new VirtualGeometryGridLayout(this.GeometryGridQuads,ClusterQuads);
        }

        protected override void OnEnable(){
            base.OnEnable();
            if(this.Layout==null){return;}
            this.ResetLodBudget();this.ResetPrediction();this.ResetGenerationDemand();
            this.selector=this.CreateSelector(Mathf.Min(this.maximumLevel,GpuMaximumLevel),this.skirtQuads);
            this.selector.TargetPixels=this.targetPixels;this.selector.Hysteresis=this.hysteresis;this.selector.ProceduralSourceMeters=this.proceduralSourceMeters;
            this.selector.ErrorMetric=this.ResolveErrorMetric();this.selector.MinimumGrazingSine=this.minimumGrazingSine;
            this.selector.ContactRegions=this.contactRegions;
            this.CollectDrawDiagnostics=Application.isEditor;
            this.ApplySelectionBudget();
            this.keyBySlot=new PlanetCellKey[this.PoolCapacity];this.used=new bool[this.PoolCapacity];this.touchedFrame=new int[this.PoolCapacity];
            this.actualBounds=new Vector4[this.PoolCapacity];this.actualValid=new bool[this.PoolCapacity];this.slotVersion=new int[this.PoolCapacity];
            this.cellFrames=new PlanetCellFrame[this.PoolCapacity];
            // 無効な配置(Behaviour)は使わない(クラスのコメントのとおり、無ければ Unity の world 空間の既定の配置になる)。GetComponent は無効な component も返す。
            // isActiveAndEnabled ではなく enabled を見る: 同じ GameObject の起動中は、後の順番の component の isActiveAndEnabled が(有効でも)まだ false で、有効な配置を外してしまう。
            IPlanetPlacement found=this.GetComponent<IPlanetPlacement>();
            this.placement=found is Behaviour behaviour&&!behaviour.enabled?null:found;
            this.slotByKey.Clear();this.requests.Clear();this.output.Clear();
            this.drawSet=new PlanetCellDrawSet(this);
            this.StarvedRequests=0;this.Evictions=0;
            for(int face=0;face<CubeSphere.FaceCount;face++){this.Request(PlanetCellKey.Root(face),float.MaxValue);}
            this.FlushRequests();
            VirtualGeometryDrawableProviders.Add(this);
        }

        /// <summary>
        /// Cell の選択を作る。既定は半径 <see cref="Radius"/> の球(Cell の原点を持ち上げる高さは <see cref="TryCellHeightShift"/>)。
        /// </summary>
        private PlanetCellSelector CreateSelector(int maximumLevel,float skirtQuads){
            return new PlanetCellSelector(this.Radius,this.SelectionAmplitude,this.Layout.CellQuads,maximumLevel,skirtQuads,this.ProvideHeightShift){HeightRange=this.TryCellHeightRange};
        }
        protected virtual bool TryCellHeightRange(in PlanetCellFrame frame,out double minimum,out double maximum){minimum=maximum=0;return false;}

        protected override void OnDisable(){
            VirtualGeometryDrawableProviders.Remove(this);this.ResetPrediction();
            this.ClearGpuRetirementTracking();
            this.ClearGpuGeometryJournals();
            this.ClearGpuResidencyMirrors();
            this.ClearIndexedStates();
            this.drawSet?.Clear();this.drawSet=null;
            this.dynamicPage?.Dispose();this.dynamicPage=null;this.resolvedMaterial=null;this.resolvedPass=-1;
            this.slotByKey.Clear();this.requests.Clear();this.output.Clear();
            this.keyBySlot=null;this.used=null;this.touchedFrame=null;this.selector=null;
            this.actualBounds=null;this.actualValid=null;this.slotVersion=null;this.cellFrames=null;
            this.placement=null;
            base.OnDisable();
        }

        // ---- PlanetCellDrawSet.IOwner ----
        bool PlanetCellDrawSet.IOwner.IsOwnerAlive=>this!=null&&this.isActiveAndEnabled;
        int PlanetCellDrawSet.IOwner.Layer=>this.gameObject.layer;
        bool PlanetCellDrawSet.IOwner.EnableFrustumCulling=>this.EnableFrustumCulling;
        bool PlanetCellDrawSet.IOwner.EnableOcclusionCulling=>this.EnableOcclusionCulling;
        bool PlanetCellDrawSet.IOwner.TryGetPage(out VirtualGeometryGpuPage page){
            page=this.dynamicPage;
            return page!=null;
        }
        bool PlanetCellDrawSet.IOwner.TryGetMaterial(out Material material,out int pass){
            material=this.resolvedMaterial;pass=this.resolvedPass;
            return material!=null&&pass>=0;
        }

        void IVirtualGeometryDrawableProvider.SetCameraSupport(Camera camera,string reason){
            this.SetUnsupported(camera,reason);
        }

        private string drawError;
        /// <summary>描画の準備(材質・GPU 資源)の失敗の理由。正常なら null。</summary>
        public string DrawError=>this.drawError;
        /// <summary>直近の描画対象の収集がどこまで進んだか(診断用。最後に収集したカメラの種類つき)。</summary>
        public string LastCollectStage{get;private set;}="never";
        /// <summary>診断用: 使い回しではない、最後に実際に集めた結果(使い回しで上書きされない)。</summary>
        public string LastCollectedStage{get;private set;}="never";

        // 共有の階層(単位格子)と、この Layer の pool の頂点・bounds からなる GPU 資源と、材質を準備する。描けなければ false(理由は DrawError)。
        private bool TryPrepareDraw(){
            if(!VirtualGeometryMaterials.TryResolveSource(this.Material,out this.resolvedMaterial,out this.resolvedPass,out string reason)){
                this.drawError=reason;this.resolvedMaterial=null;this.resolvedPass=-1;return false;
            }
            if(this.dynamicPage==null){
                if(this.PoolVertices==null||this.ClusterBounds==null){this.drawError="cell pool がありません。";return false;}
                try{this.dynamicPage=PlanarGridPage.CreateDynamic(this.PoolVertices,this.ClusterBounds,this.Layout);}
                catch(Exception error){this.drawError=error.Message;return false;}
                // page を作った時点で、選択の上限に合う描画の容量を page へ伝える(OnEnable の時点では page が無い)。
                this.ApplySelectionBudget();
            }
            this.drawError=null;
            return true;
        }

        // ---- 選択の frame の組み立て(VG の描画が camera ごと・段ごとに呼ぶ。同じ frame・視点の 2 回目は前回の結果を返す) ----
        void IVirtualGeometryDrawableProvider.CollectDrawables(Camera camera,in VirtualGeometryClusterView view,List<IVirtualGeometryDrawable> drawables){
            if(this.selector==null||camera==null){this.LastCollectStage="no-selector-or-camera";return;}
            if(this.IsUnsupported(camera)){this.LastCollectStage="unsupported-camera:"+camera.cameraType;return;}
            if(!this.TryPrepareDraw()){this.LastCollectStage="prepare-draw-failed";return;}
            this.LastCollectStage="selecting:"+camera.cameraType;
            this.PrepareLodBudget(Time.frameCount,Time.unscaledDeltaTime);
            PlanetCellDrawSet.CameraState state=this.drawSet.GetState(camera);
            // 同じ視点で再利用して早く戻る場合でも、最後の Game Camera として覚える(Scene ビューや Preview の収集を含めない)。
            if(camera.cameraType==CameraType.Game){this.lastGameCamera=camera;}
            if(this.drawSet.TryReuse(state,in view,drawables)){this.LastCollectStage="reused:"+camera.cameraType+",frame="+Time.frameCount;return;}
            IPlanetPlacement current=this.placement;
            // 配置の component が無い、破棄された、または無効なら Unity の world 空間に置く。
            if(current is Behaviour behaviour&&(behaviour==null||!behaviour.isActiveAndEnabled)){current=null;}
            if(current==null){current=this.standardPlacement;}
            if(!current.TryBeginFrame(in view,this.transform,out PlanetPlacementFrame frame)){this.LastCollectStage="placement-refused:"+camera.cameraType;this.LastCollectedStage=this.LastCollectStage;return;}
            var selectionView=new PlanetSelectionView(in frame.CameraLocal,this.selector.LogicalRadius,frame.LocalToCull,frame.CameraCull,frame.LocalToCullScale,
                frame.CullSpace.Planes,view.ProjectionScale,frame.CullSpace.NearPlane,view.Orthographic,this.horizonCulling,frame.Display);
            long selectStart=Stopwatch.GetTimestamp();
            this.TouchPinned();
            this.BeginVisibleGenerationDemand();
            try{using(PlanetTerrainGenerationMarkers.Visible.Auto())this.selector.Select(in selectionView,this,state.History,this.output,state.Scratch);}
            finally{this.collectingVisibleGeneration=false;}
            foreach(var visibleKey in this.output){this.predictionOwned.Remove(visibleKey);}
            state.Output.Clear();state.Output.AddRange(this.output);state.SelectionFrame=Time.frameCount;
            this.PrepareMorph();
            // 今回の細分化を次の frame の履歴にする(2つの集合を入れ替えて使い回す)。
            HashSet<PlanetCellKey> refined=state.Scratch;state.Scratch=state.History;state.History=refined;
            long selectEnd=Stopwatch.GetTimestamp();
            this.FlushRequests();
            long flushEnd=Stopwatch.GetTimestamp();
            int used=0;
            long describeTicks=0;long propertyTicks=0;
            int notReady=0;int describeFailed=0;int skipped=0;
            int slotVertexCount=this.Layout.SlotVertexCount;
            IVirtualGeometryDrawable aggregate=null;
            bool indexed=this.TryCollectIndexed(camera,current,in frame,in selectionView,drawables,out aggregate,out used,out notReady,out skipped,out describeTicks,out propertyTicks);
            this.LastCollectStage="collected:"+camera.cameraType+",selected="+this.output.Count+",indexed="+indexed+",notReady="+notReady+",used="+used+",camera="+frame.CameraLocal;this.LastCollectedStage=this.LastCollectStage;
            if(!indexed&&this.PackedVertexStorageActive){this.drawError="Packed terrain requires a valid indexed batch: "+IndexedTerrainReason;this.drawSet.Finish(state,0,in view,null);this.LastNotReadyCells=this.output.Count;this.LastDrawnCells=0;state.NotReadyCells=this.output.Count;state.DrawnCells=0;return;}
            // Scene View の比較表示で、変形前も描く(同じ Cell を、写像しない値でもう 1 回)。
            IPlanetComparisonPlacement comparison=current as IPlanetComparisonPlacement;
            bool drawStandard=comparison!=null&&comparison.DrawsStandard;
            if(!indexed){
            for(int i=0;i<this.output.Count;i++){
                if(!this.slotByKey.TryGetValue(this.output[i],out int slot)||!this.IsReady(slot)){notReady++;continue;}
                if(this.SkipDraw(slot)){skipped++;continue;}
                PlanetCellDrawSet.Cell cell=this.drawSet.Acquire(state,used);
                MaterialPropertyBlock block=cell.Block;
                long describeStart=Stopwatch.GetTimestamp();
                bool described=current.Describe(in frame,in this.cellFrames[slot],out Matrix4x4 objectToWorld,out Matrix4x4 objectToCull,block);
                long describeEnd=Stopwatch.GetTimestamp();
                describeTicks+=describeEnd-describeStart;
                if(!described){describeFailed++;continue;}
                this.WriteCellProperties(block,slot,in this.cellFrames[slot]);
                this.WriteMorph(block,slot,in selectionView);
                propertyTicks+=Stopwatch.GetTimestamp()-describeEnd;
                // 頂点は pool の slot から(頂点の位置は Cell の原点からの相対位置で、倍率は掛けない)。cluster の bounds も slot の表から。
                VirtualGeometryDrawPlacement placed=PlanetCellDrawSet.MakePlacement(objectToWorld,objectToCull,in frame,block,Vector3.zero);
                placed.VertexBase=slot*slotVertexCount;placed.BoundsBase=slot;
                placed.BoundsPadding=this.MorphBoundsPadding(slot);
                cell.Placed=placed;cell.Active=true;
                used++;
                drawables.Add(cell);
                this.OnCellDrawn(slot,in this.cellFrames[slot]);
                if(drawStandard){
                    PlanetCellDrawSet.Cell standardCell=this.drawSet.Acquire(state,used);
                    MaterialPropertyBlock standardBlock=standardCell.Block;
                    if(comparison.DescribeStandard(in frame,in this.cellFrames[slot],out Matrix4x4 standardWorld,out Matrix4x4 standardCull,standardBlock)){
                        this.WriteCellProperties(standardBlock,slot,in this.cellFrames[slot]);
                        this.WriteMorph(standardBlock,slot,in selectionView);
                        VirtualGeometryDrawPlacement standardPlaced=PlanetCellDrawSet.MakePlacement(standardWorld,standardCull,in frame,standardBlock,Vector3.zero);
                        standardPlaced.VertexBase=slot*slotVertexCount;standardPlaced.BoundsBase=slot;
                        standardPlaced.BoundsPadding=this.MorphBoundsPadding(slot);
                        standardCell.Placed=standardPlaced;standardCell.Active=true;
                        used++;
                        drawables.Add(standardCell);
                    }
                }
            }
            }
            this.drawSet.Finish(state,used,in view,aggregate);
            // 比較表示の変形前を描いた結果を Omni へ報告する(comparison-status の externalStandard。数で確かめるため)。
            if(comparison!=null&&(drawStandard||comparison.DrawsStandardOnly)){
                global::Omni.ExternalDrawPaths.ReportStandardComparison(this,used,indexed&&drawStandard?"indexed terrain draws no extra standard cells":null);
            }
            if(this.CollectDrawDiagnostics&&!indexed){this.RequestDrawDiagnostics(camera);}
            long prepareEnd=Stopwatch.GetTimestamp();
            double toMilliseconds=1000.0/Stopwatch.Frequency;
            this.LastSelectMilliseconds=(float)((selectEnd-selectStart)*toMilliseconds);
            this.LastFlushMilliseconds=(float)((flushEnd-selectEnd)*toMilliseconds);
            this.LastPrepareMilliseconds=(float)((prepareEnd-flushEnd)*toMilliseconds);
            this.LastProjectionScale=view.ProjectionScale;
            this.LastSelectFrame=Time.frameCount;
            this.LastNotReadyCells=notReady;this.LastDescribeFailedCells=describeFailed;state.NotReadyCells=notReady;
            if(this.CollectCameraDiagnostics){
                this.cameraDiagnostics[camera.name]="selected="+this.output.Count+" drawn="+used+" notReady="+notReady+" skipped="+skipped+" levels="+this.DescribeSelectedLevels()+" altitude="+selectionView.CameraAltitude.ToString("R")+" projection="+view.ProjectionScale.ToString("R")+" cone="+(frame.CullSpace.Planes!=null&&frame.CullSpace.Planes.Length>0&&frame.CullSpace.Planes[0].distance<1e29f)+
                    " budget="+this.selector.MaximumSelectedCells+this.DescribeDrawDiagnostics(camera,indexed)+
                    " selectMs="+((selectEnd-selectStart)*1000.0/Stopwatch.Frequency).ToString("0.0")+" flushMs="+((flushEnd-selectEnd)*1000.0/Stopwatch.Frequency).ToString("0.0")+" prepareMs="+((prepareEnd-flushEnd)*1000.0/Stopwatch.Frequency).ToString("0.0")+
                    " indexed="+(aggregate!=null)+" indexedReason="+this.IndexedTerrainReason+" geomorph="+this.Geomorph+" morphed="+this.LastMorphedCells+" unmorphable="+this.LastUnmorphableCells+
                    " basePixels="+this.TargetPixels.ToString("R")+" effectivePixels="+this.selector.TargetPixels.ToString("R")+" lodMultiplier="+this.LodBudgetMultiplier.ToString("R")+" lodBudget="+this.ActiveLodBudgetMode;
            }
            this.LastDrawnCells=used;state.DrawnCells=used;
            this.LastDescribeMilliseconds=(float)(describeTicks*toMilliseconds);
            this.LastPropertiesMilliseconds=(float)(propertyTicks*toMilliseconds);
            if(Time.frameCount%120==0){this.drawSet.Sweep();this.SweepIndexedStates();}
        }

        // 描画の共有 buffer の溢れ(穴)を、120 frame ごとに 1 回、非同期に読み戻す。読み戻しは 1 回に 1 つ。
        private void RequestDrawDiagnostics(Camera camera){
            if(this.drawDiagnosticsInFlight||this.dynamicPage==null||!SystemInfo.supportsAsyncGPUReadback){return;}
            int frame=Time.frameCount;
            if(frame-this.lastDrawDiagnosticsFrame<120){return;}
            VirtualGeometrySelectionBatch batch=this.dynamicPage.FindBatch(camera,false);
            if(batch==null){return;}
            this.lastDrawDiagnosticsFrame=frame;this.drawDiagnosticsInFlight=true;
            int selected=this.output.Count;
            batch.RequestTotals((totals,capacity)=>{
                this.drawDiagnosticsInFlight=false;
                if(this==null||totals==null){return;}
                this.DemandedIndices=totals[0];this.DroppedClusters=totals[1];this.VisibleIndexCapacityForDiagnostics=capacity;
                if(totals[1]==0){return;}
                this.DrawOverflowReports++;
                float now=Time.realtimeSinceStartup;
                if(now-this.lastOverflowWarning<10f){return;}
                this.lastOverflowWarning=now;
                UnityEngine.Debug.LogWarning("[VG] "+this.name+": 描画の共有 buffer が溢れ、"+totals[1]+" cluster を描けていません(画面に穴が開きます)。要る index="+totals[0]+" 容量="+capacity+" 選んだ Cell="+selected+
                    " 選択の上限="+(this.selector!=null?this.selector.MaximumSelectedCells:0)+"。",this);
            });
        }

        // 生成済みの Cell は、生成に使った値を返す(選択の frame と slot の frame が、常に同じ原点になる)。まだなら派生クラスに聞く。
        private bool ProvideHeightShift(in PlanetCellFrame sphereFrame,out float shift){
            if(this.slotByKey.TryGetValue(sphereFrame.Key,out int slot)){
                shift=this.cellFrames[slot].HeightShift;
                return true;
            }
            return this.TryCellHeightShift(in sphereFrame,out shift);
        }

        /// <summary>
        /// Cell の原点を半径 R の球面から外向きに持ち上げる高さ(m)。頂点は持ち上げた原点からの相対位置になり、起伏の大きな天体でも高さ方向の成分が小さく保たれる。
        /// 同じ Cell には常に同じ値を返すこと。既定は 0(持ち上げない)。sphereFrame は持ち上げていない Cell の値(<see cref="PlanetCellFrame.SphereOrigin"/> など)。
        /// </summary>
        protected virtual bool TryCellHeightShift(in PlanetCellFrame sphereFrame,out float shift){
            shift=0f;
            return true;
        }

        /// <summary>
        /// Cell の draw の MaterialPropertyBlock に、この Layer の shader が使う値を書く(配置が書く値の後に呼ぶ)。
        /// _PlanetCellUp: xyz=Cell の原点の外向きの単位方向(object 空間)、w=Cell の原点の惑星の中心からの距離(R+HeightShift)。
        /// _PlanetCellQuad: x=この階層の quad の弧長。
        /// _PlanetCellRef: xyz=Cell の原点 − 基準点(<see cref="SetReferencePoint"/>)を Logical で引いてから float にしたもの(object 空間)、w=基準点があれば 1。
        /// 派生クラスは base を呼んでから、自分の値を足す。
        /// </summary>
        protected virtual void WriteCellProperties(MaterialPropertyBlock block,int slot,in PlanetCellFrame frame){
            Vector3 up=frame.ApproximateOrigin.normalized;
            block.SetVector(PlanetCellUpId,new Vector4(up.x,up.y,up.z,this.Radius+frame.HeightShift));
            block.SetVector(PlanetCellQuadId,new Vector4(this.selector.QuadArc(frame.Key.Level),0,0,0));
            Vector4 reference=Vector4.zero;
            if(this.hasReference&&LogicalVector3.TrySubtract(frame.Origin,this.referencePoint,out LogicalVector3 difference)&&difference.TryToFloat3(out Unity.Mathematics.float3 value)){
                reference=new Vector4(value.x,value.y,value.z,1f);
            }
            block.SetVector(PlanetCellRefId,reference);
        }

        /// <summary>
        /// 基準点(惑星のローカル座標、Logical)を決める。shader は Cell の原点からの差を、基準点からの差(_PlanetCellRef)として受け取れる。
        /// 基準点の近くの模様(目盛りなど)を、惑星の大きさによらず mm の精度で描くために使う。
        /// </summary>
        public void SetReferencePoint(in LogicalVector3 planetLocalPoint){
            this.referencePoint=planetLocalPoint;this.hasReference=true;
        }

        public void ClearReferencePoint(){
            this.hasReference=false;
        }

        /// <summary>この frame に描く Cell ごとに呼ぶ(時間で動く Layer が作り直しを予約するなど)。既定では何もしない。</summary>
        protected virtual void OnCellDrawn(int slot,in PlanetCellFrame frame){
        }

        /// <summary>
        /// slot の Cell を、この frame は draw にしない(描いても描かなくても画像が変わらないと、派生クラスが保証できるとき true)。
        /// 飛ばした Cell は <see cref="OnCellDrawn"/> も呼ばない。既定は false。
        /// </summary>
        protected virtual bool SkipDraw(int slot){
            return false;
        }

        /// <summary>slot が今割り当てられている Cell の中心の値(生成に使う値)。slot が使われていなければ false。</summary>
        protected bool TryGetSlotFrame(int slot,out PlanetCellFrame frame){
            frame=default;
            if(this.used==null||slot<0||slot>=this.used.Length||!this.used[slot]){return false;}
            frame=this.cellFrames[slot];
            return true;
        }

        /// <summary>
        /// slot の Cell の実際の bounds(Cell の原点からの中心 xyz、半径 w)を設定する。頂点を CPU で作る派生クラスが、生成と同時に設定する
        /// (GPU からの読み戻しを待たない)。
        /// </summary>
        protected void SetSlotBounds(int slot,Vector4 bounds){
            if(this.actualBounds==null||slot<0||slot>=this.actualBounds.Length){return;}
            if(float.IsNaN(bounds.w)||float.IsInfinity(bounds.w)){this.InvalidBounds++;return;}
            this.actualBounds[slot]=bounds;this.actualValid[slot]=true;
        }

        /// <summary>
        /// 接地の領域(惑星のローカル座標の点、半径 m、Cell の階層)。領域に掛かる Cell は、描くときにちょうどこの階層まで細かくし、それより細かくしない
        /// (描く三角形が、接地の計算(<see cref="PlanetTerrainContact"/>)に使った三角形と同じになる)。領域の Cell は毎 frame 使ったことにして退避させない。
        /// </summary>
        /// <param name="prefetch">
        /// true なら、領域の Cell へ降りる道（<see cref="PlanetCellLocator.AddDescentPath"/>）も先に生成して残す。
        /// 領域が画面に入る前（月が遠く、視錐台の外）でも、入った時点で領域の階層まで降りられる。1 つの領域でおよそ 階層数 × 4 の slot を使う。
        /// </param>
        public void SetContactRegions(IReadOnlyList<PlanetContactRegion> regions,bool prefetch=false){
            this.contactPrefetchEnabled=prefetch;
            this.contactRegions.Clear();
            if(regions!=null){this.contactRegions.AddRange(regions);}
            this.MarkPinnedGpuResidencyDirty();
            this.pinned.Clear();this.pinnedPath.Clear();
            if(this.selector!=null){this.selector.ContactRegions=this.contactRegions;}
            for(int r=0;r<this.contactRegions.Count;r++){
                PlanetContactRegion region=this.contactRegions[r];
                foreach(PlanetCellKey key in PlanetCellLocator.KeysAround(in region.Point,region.Radius,region.Level,this.Radius)){
                    this.pinned.Add(key);
                    if(!prefetch){continue;}
                    PlanetCellLocator.AddDescentPath(in key,this.pinnedPath);
                }
            }
            this.pinnedPath.ExceptWith(this.pinned);
            // 降り道が pool の 1/4 を超えるなら使わない。小さい pool（WebGPU は約 900 slot）では、選択に使う slot を圧迫する。
            // 領域の点が面の中心だと Cell の角が全階層で 4 本の鎖に分かれ、降り道が 408 slot になった（月、領域の Cell は 76）。降り道は精度の約束ではなく先読みなので、省いても描画は変わらない（要る Cell は選択が要求する）。
            if(this.pinnedPath.Count>this.PoolCapacity/4){this.pinnedPath.Clear();}
            // 領域の Cell は選択の上限の外なので、その分の描画の容量を足す。
            this.ApplySelectionBudget();
            this.MarkPinnedGpuResidencyDirty();
        }

        public IReadOnlyList<PlanetContactRegion> ContactRegions=>this.contactRegions;
        private bool contactPrefetchEnabled;
        public bool ContactPrefetchEnabled=>this.contactPrefetchEnabled&&this.contactRegions.Count>0;
        /// <summary>接地の領域の Cell と、降りる道（<see cref="SetContactRegions"/> の prefetch）がすべて生成済みか。周囲の先読みは含まない。</summary>
        public bool ContactRegionsReady{
            get{
                foreach(PlanetCellKey key in this.pinned){if(!this.IsReady(in key)){return false;}}
                foreach(PlanetCellKey key in this.pinnedPath){if(!this.IsReady(in key)){return false;}}
                return true;
            }
        }
        public int PinnedCells=>this.pinned.Count+this.pinnedPath.Count;

        // 接地の領域の Cell と降りる道を、毎 frame 使ったことにし、無ければ生成を要求する(選択の外でも退避させない)。祖先は、子が割り当てられている間は退避されない。
        private void TouchPinned(){
            foreach(PlanetCellKey key in this.pinned){
                if(this.slotByKey.TryGetValue(key,out int slot)){this.RequestCpuGeneration(slot);this.Touch(in key);}else{this.Request(in key,float.MaxValue*0.5f);}
            }
            foreach(PlanetCellKey key in this.pinnedPath){
                if(this.slotByKey.ContainsKey(key)){this.Touch(in key);}else{this.Request(in key,float.MaxValue*0.25f);}
            }
        }


        /// <summary>検証用。Cell が割り当てられている slot。</summary>
        protected bool TryGetSlotForDiagnostics(in PlanetCellKey key,out int slot){
            return this.slotByKey.TryGetValue(key,out slot);
        }

        /// <summary>slot が今割り当てられている Cell の世代(slot を別の Cell に使い直すと変わる。生成の結果を、作り始めたときの Cell と照合するのに使う)。</summary>
        protected int SlotVersion(int slot){
            return this.slotVersion[slot];
        }

        /// <summary>検証用。生成済みの Cell の頂点(Cell の原点からの相対位置)と、Cell の中心の値を返す。</summary>
        public bool TryReadbackCellForDiagnostics(in PlanetCellKey key,out VirtualGeometryPackedVertex[] vertices,out PlanetCellFrame frame){
            vertices=null;frame=default;
            if(!this.slotByKey.TryGetValue(key,out int slot)||!this.IsReady(slot)){return false;}
            vertices=this.ReadbackSlotVerticesForDiagnostics(slot);frame=this.cellFrames[slot];
            return true;
        }

        public bool IsReady(in PlanetCellKey key){
            return this.slotByKey.TryGetValue(key,out int slot)&&this.IsReady(slot)&&(!this.pinned.Contains(key)||this.IsCpuGeometryReady(slot));
        }

        /// <summary>
        /// 直近の frame に、描画の選択が細かくしたいのに Cell がまだ無くて待った数(重複を含む。診断用)。
        /// 0 なら、描画は望む細かさに追いついている。先読みの効果を測るのに使う。
        /// </summary>
        public int VisibleWaitingCells=>this.visibleWaitingFrame>=Time.frameCount-1?this.visibleWaitingCount:0;
        private int visibleWaitingCount,visibleWaitingCounting,visibleWaitingFrame=-1;
        // 描画の選択の始めに呼ぶ。frame が変わったら、前の frame の数を確定する。
        private void RollVisibleWaiting(){if(this.visibleWaitingFrame!=Time.frameCount){this.visibleWaitingCount=this.visibleWaitingCounting;this.visibleWaitingCounting=0;this.visibleWaitingFrame=Time.frameCount;}}
        public void Request(in PlanetCellKey key,float priority){
            if(this.collectingVisibleGeneration&&priority>=0&&!this.IsReady(in key)){this.visibleWaitingCounting++;}
            this.ObserveVisibleGeneration(in key);
            if(this.slotByKey.ContainsKey(key)){return;}
            if(this.requests.TryGetValue(key,out float existing)&&existing>=priority){return;}
            this.requests[key]=priority;
        }

        public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
            offset=default;radius=0;
            if(!this.slotByKey.TryGetValue(key,out int slot)||!this.actualValid[slot]){return false;}
            Vector4 bounds=this.actualBounds[slot];
            offset=new Vector3(bounds.x,bounds.y,bounds.z);radius=bounds.w;
            return true;
        }

        /// <summary>slot を最後に使った(要求・選択した) frame。生成を待つ slot の優先順位(新しいものから)に使う。</summary>
        protected int SlotTouchedFrame(int slot){return this.touchedFrame[slot];}

        public void Touch(in PlanetCellKey key){
            this.ObserveVisibleGeneration(in key);
            if(this.slotByKey.TryGetValue(key,out int slot)){this.touchedFrame[slot]=Time.frameCount;}
        }

        // 要求を優先度の高い順に slot へ割り当て、生成を予約する。1 frame に割り当てる数は生成予算の数倍まで。
        private void FlushRequests(){
            using var measure=PlanetTerrainGenerationMarkers.Flush.Auto();
            if(this.requests.Count==0||this.keyBySlot==null){return;}
            this.flushingRequests=true;this.requiredProtectionCached=false;this.evictionCandidatesBuilt=false;
            try{this.FlushRequestBatch();}
            finally{this.flushingRequests=false;this.requiredProtectionCached=false;this.evictionCandidatesBuilt=false;this.evictionCandidates.Clear();}
        }
        private bool flushingRequests,requiredProtectionCached;
        private static readonly Unity.Profiling.ProfilerMarker FlushFrameMarker=new Unity.Profiling.ProfilerMarker("Omni.Terrain.Allocation.Frame"),FlushAllocateMarker=new Unity.Profiling.ProfilerMarker("Omni.Terrain.Allocation.Slot"),FlushSubmitMarker=new Unity.Profiling.ProfilerMarker("Omni.Terrain.Allocation.Submit"),EvictMarker=new Unity.Profiling.ProfilerMarker("Omni.Terrain.Allocation.Evict");
        protected virtual void BeginRequestFramePreparation(IReadOnlyList<KeyValuePair<PlanetCellKey,float>> requests,int limit){}
        protected virtual bool TryGetRequestFrame(in PlanetCellKey key,out PlanetCellFrame frame){frame=this.selector.Frame(in key);return true;}
        private void FlushRequestBatch(){
            this.requestOrder.Clear();this.requestOrder.AddRange(this.requests);this.requests.Clear();
            this.requestOrder.Sort((a,b)=>b.Value.CompareTo(a.Value));
            int limit=this.GenerationBudget*4;
            this.BeginRequestFramePreparation(this.requestOrder,limit);
            for(int i=0;i<this.requestOrder.Count&&i<limit;i++){
                PlanetCellKey key=this.requestOrder[i].Key;
                if(this.slotByKey.ContainsKey(key)){continue;}
                PlanetCellFrame frame;using(FlushFrameMarker.Auto())if(!this.TryGetRequestFrame(in key,out frame)){this.requests[key]=this.requestOrder[i].Value;continue;}
                bool predicted=this.requestOrder[i].Value<0;
                int slot;
                using(FlushAllocateMarker.Auto()){
                if(predicted&&this.requiredWanted.Contains(key)){
                    if(!this.PredictionEnabled)continue;
                    if(!this.TryAllocateRequired(out slot)){
                        // 保護集合と空きはこの同期batch中に変わらない。同じ容量失敗を後続セルでも繰り返さない。
                        this.DeferRequestsForGpuResidency(i);break;
                    }
                }else if(predicted){
                    if(!this.PredictionEnabled||!this.predictionWanted.Contains(key)||!this.TryAllocatePrediction(out slot))continue;
                    this.predictionOwned.Add(key);
                }else if(!this.TryAllocateSlot(out slot)){
                    if(this.DeferRequestsForGpuResidency(i)){break;}
                    if(!this.TryEvict()||!this.TryAllocateSlot(out slot)){
                        this.StarvedRequests+=this.requestOrder.Count-i;
                        this.WarnStarved();
                        break;
                    }
                }
                }
                using(FlushSubmitMarker.Auto()){
                this.slotByKey.Add(key,slot);this.keyBySlot[slot]=key;this.used[slot]=true;this.touchedFrame[slot]=Time.frameCount;
                this.actualValid[slot]=false;this.slotVersion[slot]=++this.versionCounter;
                this.cellFrames[slot]=frame;
                this.RequestGeneration(slot);
                }
            }
        }

        private float lastStarvedWarning=-100f;

        // pool が足りず、割り当てられない要求が出た（粗い Cell が残る）ことを、黙らせない。間隔を空けて警告する（2026-10-21。以前は数えるだけで、俯瞰の平らな粗い面の原因に気づけなかった）。
        private void WarnStarved(){
            float now=Time.realtimeSinceStartup;
            if(now-this.lastStarvedWarning<10f){return;}
            this.lastStarvedWarning=now;
            UnityEngine.Debug.LogWarning("[VG] "+this.name+": Cell の pool が足りず、割り当てられない要求があります（粗い Cell が残ります）。pool="+this.PoolCapacity+" 使用="+this.UsedSlots+" 選択の上限="+(this.selector!=null?this.selector.MaximumSelectedCells:0)+" 累計="+this.StarvedRequests+"。poolCapacity を増やしてください。",this);
        }

        // 今 frame に使っておらず、子の slot も持たない Cell のうち、最も長く使っていないものを返す。root は返さない。
        private bool TryEvict(){
            using var measure=EvictMarker.Auto();
            if(this.GpuResidencyReaders>0||this.gpuRetirementTracker!=null){return false;}
            int best=-1;int oldest=int.MaxValue;int frame=Time.frameCount;
            if(this.flushingRequests){best=this.FindBatchEviction(frame);}
            else{
            for(int slot=0;slot<this.used.Length;slot++){
                if(!this.used[slot]||this.touchedFrame[slot]>=frame){continue;}
                PlanetCellKey key=this.keyBySlot[slot];
                if(key.Level==0||this.requiredWanted.Contains(key)||this.HasAllocatedChild(in key)){continue;}
                if(this.touchedFrame[slot]<oldest){oldest=this.touchedFrame[slot];best=slot;}
            }
            }
            if(best<0){return false;}
            this.predictionOwned.Remove(this.keyBySlot[best]);
            this.slotByKey.Remove(this.keyBySlot[best]);this.used[best]=false;
            this.ReleaseSlot(best);
            this.Evictions++;
            if(this.flushingRequests&&this.evictionCandidatesBuilt){var parent=this.keyBySlot[best].Parent();if(this.slotByKey.TryGetValue(parent,out int parentSlot))this.OfferEviction(parentSlot,frame);}
            return true;
        }

        private readonly struct EvictionCandidate{
            public readonly int Slot,Touched,Version;
            public EvictionCandidate(int slot,int touched,int version){this.Slot=slot;this.Touched=touched;this.Version=version;}
        }
        private readonly List<EvictionCandidate> evictionCandidates=new List<EvictionCandidate>();
        private bool evictionCandidatesBuilt;
        private static bool EarlierEviction(EvictionCandidate a,EvictionCandidate b)=>a.Touched<b.Touched||(a.Touched==b.Touched&&a.Slot<b.Slot);
        private bool CanEvictOrdinary(int slot,int frame){
            if(!this.used[slot]||this.touchedFrame[slot]>=frame)return false;
            var key=this.keyBySlot[slot];return key.Level>0&&!this.requiredWanted.Contains(key)&&!this.HasAllocatedChild(in key);
        }
        private void OfferEviction(int slot,int frame){
            if(!this.CanEvictOrdinary(slot,frame))return;
            var value=new EvictionCandidate(slot,this.touchedFrame[slot],this.slotVersion[slot]);
            int index=this.evictionCandidates.Count;this.evictionCandidates.Add(value);
            while(index>0){int parent=(index-1)/2;var other=this.evictionCandidates[parent];if(!EarlierEviction(value,other))break;this.evictionCandidates[index]=other;index=parent;}
            this.evictionCandidates[index]=value;
        }
        private EvictionCandidate PopEviction(){
            var result=this.evictionCandidates[0];int last=this.evictionCandidates.Count-1;var value=this.evictionCandidates[last];this.evictionCandidates.RemoveAt(last);
            if(last==0)return result;
            int index=0;
            while(index*2+1<last){int child=index*2+1;if(child+1<last&&EarlierEviction(this.evictionCandidates[child+1],this.evictionCandidates[child]))child++;if(!EarlierEviction(this.evictionCandidates[child],value))break;this.evictionCandidates[index]=this.evictionCandidates[child];index=child;}
            this.evictionCandidates[index]=value;return result;
        }
        private int FindBatchEviction(int frame){
            if(!this.evictionCandidatesBuilt){this.evictionCandidates.Clear();for(int slot=0;slot<this.used.Length;slot++)this.OfferEviction(slot,frame);this.evictionCandidatesBuilt=true;}
            while(this.evictionCandidates.Count>0){
                var candidate=this.PopEviction();int slot=candidate.Slot;
                if(this.slotVersion[slot]!=candidate.Version||!this.CanEvictOrdinary(slot,frame))continue;
                if(this.touchedFrame[slot]!=candidate.Touched){this.OfferEviction(slot,frame);continue;}
                return slot;
            }
            return -1;
        }

        private bool HasAllocatedChild(in PlanetCellKey key){
            if(key.Level>=PlanetCellCoordinate.Bits){return false;}
            for(int child=0;child<4;child++){
                if(this.slotByKey.ContainsKey(key.Child(child))){return true;}
            }
            return false;
        }
    }
}
