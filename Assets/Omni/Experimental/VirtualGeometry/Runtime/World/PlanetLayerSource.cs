using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>
    /// 惑星の Layer(地形、海など)を、cube-sphere の Cell の実行時生成 cluster で描く共通部分。惑星の中心はこの GameObject の原点。
    /// Cell の選択は <see cref="PlanetCellSelector"/>、頂点の生成は派生クラスの compute(<see cref="GeneratorResource"/>)が行う。
    /// Cell と pool の slot の対応を持ち、pool が足りないときは使っていない Cell を下(葉)から退避する。
    /// 頂点は Cell の原点(Cell の中心の方向の地表の高さの点、惑星のローカル座標。<see cref="PlanetCellFrame.Origin"/>)からの相対位置で持ち、Cell ごとに draw する。
    /// 惑星を置く空間は <see cref="IPlanetPlacement"/> が決める(OnEnable の時に同じ GameObject にある実装。無い、または無効なら Unity の world 空間)。
    /// Cell の原点と GPU に渡す値は Logical 精度で求める(<see cref="PlanetCellFrame"/>)。頂点の誤差は惑星の大きさではなく Cell の大きさに比例する。
    /// </summary>
    [ExecuteAlways]
    public abstract class PlanetLayerSource:VirtualGeometryClusterSource,IPlanetCellResidency,global::Omni.Logical.INavigationBoundsSource{
        public const int CellQuads=64;
        public const int ClusterQuads=8;
        /// <summary>選べる最大の階層。Cell の中心の値を Logical で正確に作れる範囲(<see cref="PlanetCellFrame.MaximumLevel"/>)。</summary>
        public const int GpuMaximumLevel=PlanetCellFrame.MaximumLevel;

        [SerializeField,Min(0.1f)] private float targetPixels=2;
        [SerializeField,Range(0,0.5f)] private float hysteresis=0.1f;
        [SerializeField,Range(0,GpuMaximumLevel)] private int maximumLevel=16;
        [SerializeField,Min(0)] private float skirtQuads=2;
        [SerializeField] private bool horizonCulling=true;

        private PlanetCellSelector selector;
        private ComputeShader generator;
        private int kernel=-1;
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
        private readonly Dictionary<Camera,List<MaterialPropertyBlock>> drawProperties=new Dictionary<Camera,List<MaterialPropertyBlock>>();
        private readonly Dictionary<Camera,HashSet<PlanetCellKey>> history=new Dictionary<Camera,HashSet<PlanetCellKey>>();
        private readonly Dictionary<PlanetCellKey,float> requests=new Dictionary<PlanetCellKey,float>();
        private readonly List<KeyValuePair<PlanetCellKey,float>> requestOrder=new List<KeyValuePair<PlanetCellKey,float>>();
        private readonly List<PlanetCellKey> output=new List<PlanetCellKey>();
        private HashSet<PlanetCellKey> refinedScratch=new HashSet<PlanetCellKey>();
        private readonly List<PlanetContactRegion> contactRegions=new List<PlanetContactRegion>();
        private readonly HashSet<PlanetCellKey> pinned=new HashSet<PlanetCellKey>();

        /// <summary>惑星の半径 R(高さ 0 の球面。Cell の原点はこの球面から <see cref="PlanetCellFrame.HeightShift"/> だけ持ち上げた点)。</summary>
        public abstract float Radius{get;}
        /// <summary>頂点が半径 R から離れうる最大の距離(選択の bounds に含める)。</summary>
        protected abstract float SelectionAmplitude{get;}

        /// <summary>
        /// Scene View の接近・飛行の基準になる大きさ(Renderer を持たないので宣言する)。既定は、この GameObject の原点を中心にした
        /// 半径 R+振幅の球を包む立方体。形が違う派生クラス(平面)は上書きする。
        /// </summary>
        public virtual bool TryGetNavigationLocalBounds(out Bounds localBounds){
            float size=(this.Radius+this.SelectionAmplitude)*2f;
            localBounds=new Bounds(Vector3.zero,new Vector3(size,size,size));
            return size>0f&&!float.IsNaN(size)&&!float.IsInfinity(size);
        }
        /// <summary>頂点を生成する compute の Resources のパス(kernel 名は Generate)。</summary>
        protected abstract string GeneratorResource{get;}

        public float TargetPixels{get=>this.targetPixels;set{this.targetPixels=value;if(this.selector!=null){this.selector.TargetPixels=value;}}}
        public int MaximumLevel=>this.maximumLevel;
        public PlanetCellSelector Selector=>this.selector;
        /// <summary>直近の選択で選んだ Cell(<see cref="SkipDraw"/> で描かずに飛ばした Cell と、まだ描けない Cell を含む。描いた数は <see cref="LastDrawnCells"/>)。</summary>
        public IReadOnlyList<PlanetCellKey> LastSelected=>this.output;
        public int UsedSlots=>this.slotByKey.Count;
        /// <summary>slot が足りず、退避できる Cell も無かったために生成できなかった要求の累計。</summary>
        /// <summary>
        /// 1 回の選択で選ぶ Cell の数の上限を、pool の slot 数のこの割合にする。選ぶ Cell（葉）のほか、その親（細分化の途中）と、生成中の子が pool に要る
        /// （resident は葉の約 1.4 倍に生成中の分）ので、半分未満にする。バランス補正の 1.25 倍を含めても pool の約 0.4 倍の葉に収める。pool が小さい WebGPU（935）で、必要な Cell の集合が pool を超えて固まるのを避ける。
        /// </summary>
        public const float SelectedCellBudgetFraction=0.32f;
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
        /// <summary>直近の draw の選択で、draw にした Cell の数と、描かなくても画像が変わらないとして <see cref="SkipDraw"/> が飛ばした Cell の数(診断用)。</summary>
        public int LastDrawnCells{get;private set;}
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
        public int LastSkippedCells{get;private set;}

        /// <summary>選択の設定を変える。有効なまま変えた場合は無効化して作り直す。</summary>
        protected void ConfigureSelection(int maximumLevel,float targetPixels){
            this.maximumLevel=Mathf.Clamp(maximumLevel,0,GpuMaximumLevel);this.targetPixels=targetPixels;
        }

        /// <summary>有効なら無効化して作り直す(形の設定を変えたとき)。</summary>
        protected void Rebuild(){
            if(this.isActiveAndEnabled){this.OnDisable();this.OnEnable();}
        }

        protected override VirtualGeometryGridLayout CreateLayout(){
            return new VirtualGeometryGridLayout(CellQuads,ClusterQuads);
        }

        protected override void OnEnable(){
            base.OnEnable();
            if(this.Layout==null){return;}
            this.selector=this.CreateSelector(Mathf.Min(this.maximumLevel,GpuMaximumLevel),this.skirtQuads);
            this.selector.TargetPixels=this.targetPixels;this.selector.Hysteresis=this.hysteresis;
            this.selector.MaximumSelectedCells=Mathf.Max(16,(int)(this.PoolCapacity*SelectedCellBudgetFraction));
            this.selector.ContactRegions=this.contactRegions;
            this.keyBySlot=new PlanetCellKey[this.PoolCapacity];this.used=new bool[this.PoolCapacity];this.touchedFrame=new int[this.PoolCapacity];
            this.actualBounds=new Vector4[this.PoolCapacity];this.actualValid=new bool[this.PoolCapacity];this.slotVersion=new int[this.PoolCapacity];
            this.cellFrames=new PlanetCellFrame[this.PoolCapacity];
            // 無効な配置(Behaviour)は使わない(クラスのコメントのとおり、無ければ Unity の world 空間の既定の配置になる)。GetComponent は無効な component も返す。
            // isActiveAndEnabled ではなく enabled を見る: 同じ GameObject の起動中は、後の順番の component の isActiveAndEnabled が(有効でも)まだ false で、有効な配置を外してしまう。
            IPlanetPlacement found=this.GetComponent<IPlanetPlacement>();
            this.placement=found is Behaviour behaviour&&!behaviour.enabled?null:found;
            this.slotByKey.Clear();this.history.Clear();this.requests.Clear();this.output.Clear();
            this.StarvedRequests=0;this.Evictions=0;
            if(this.selector.IsPlane){
                this.Request(PlanetCellKey.Root(PlanetCellSelector.PlaneFace),float.MaxValue);
            }else{
                for(int face=0;face<CubeSphere.FaceCount;face++){this.Request(PlanetCellKey.Root(face),float.MaxValue);}
            }
            this.FlushRequests();
        }

        /// <summary>
        /// Cell の選択を作る。既定は半径 <see cref="Radius"/> の球(Cell の原点を持ち上げる高さは <see cref="TryCellHeightShift"/>)。
        /// 平面の Layer は <see cref="PlanetCellSelector.CreatePlane"/> で作った選択を返す(原点を持ち上げず、<see cref="WriteCellProperties"/> の球の値を平面の値に直すこと)。
        /// </summary>
        protected virtual PlanetCellSelector CreateSelector(int maximumLevel,float skirtQuads){
            return new PlanetCellSelector(this.Radius,this.SelectionAmplitude,CellQuads,maximumLevel,skirtQuads,this.ProvideHeightShift);
        }

        protected override void OnCameraReleased(Camera camera){
            this.history.Remove(camera);this.drawProperties.Remove(camera);
        }

        protected override void OnDisable(){
            this.slotByKey.Clear();this.history.Clear();this.requests.Clear();this.output.Clear();
            this.keyBySlot=null;this.used=null;this.touchedFrame=null;this.selector=null;
            this.actualBounds=null;this.actualValid=null;this.slotVersion=null;this.cellFrames=null;
            this.placement=null;this.drawProperties.Clear();
            base.OnDisable();
        }

        protected override void SelectDraws(in VirtualGeometryClusterView view,VirtualGeometryClusterDraws draws){
            if(this.selector==null){return;}
            IPlanetPlacement current=this.placement;
            // 配置の component が無い、破棄された、または無効なら Unity の world 空間に置く。
            if(current is Behaviour behaviour&&(behaviour==null||!behaviour.isActiveAndEnabled)){current=null;}
            if(current==null){current=this.standardPlacement;}
            if(!current.TryBeginFrame(in view,this.transform,out PlanetPlacementFrame frame)){return;}
            draws.CullSpace=frame.CullSpace;
            var selectionView=new PlanetSelectionView(in frame.CameraLocal,this.selector.LogicalRadius,frame.LocalToCull,frame.CameraCull,frame.LocalToCullScale,
                frame.CullSpace.Planes,view.ProjectionScale,frame.CullSpace.NearPlane,view.Orthographic,this.horizonCulling);
            if(!this.history.TryGetValue(view.Camera,out HashSet<PlanetCellKey> previous)){
                previous=new HashSet<PlanetCellKey>();this.history.Add(view.Camera,previous);
            }
            long selectStart=Stopwatch.GetTimestamp();
            this.TouchPinned();
            this.selector.Select(in selectionView,this,previous,this.output,this.refinedScratch);
            long selectEnd=Stopwatch.GetTimestamp();
            // 今回の細分化を次の frame の履歴にする(2つの集合を入れ替えて使い回す)。
            this.history[view.Camera]=this.refinedScratch;this.refinedScratch=previous;
            this.FlushRequests();
            long flushEnd=Stopwatch.GetTimestamp();
            List<MaterialPropertyBlock> blocks=null;
            if((current.UsesProperties||this.UsesCellProperties)&&!this.drawProperties.TryGetValue(view.Camera,out blocks)){
                blocks=new List<MaterialPropertyBlock>();this.drawProperties.Add(view.Camera,blocks);
            }
            int used=0;
            long describeTicks=0;long propertyTicks=0;
            int notReady=0;int describeFailed=0;int skipped=0;int drawn=0;
            for(int i=0;i<this.output.Count;i++){
                if(!this.slotByKey.TryGetValue(this.output[i],out int slot)||!this.IsReady(slot)){notReady++;continue;}
                if(this.SkipDraw(slot)){skipped++;continue;}
                MaterialPropertyBlock block=null;
                if(blocks!=null){
                    if(used==blocks.Count){blocks.Add(new MaterialPropertyBlock());}
                    block=blocks[used++];
                }
                long describeStart=Stopwatch.GetTimestamp();
                bool described=current.Describe(in frame,in this.cellFrames[slot],out Matrix4x4 objectToWorld,out Matrix4x4 objectToCull,block);
                long describeEnd=Stopwatch.GetTimestamp();
                describeTicks+=describeEnd-describeStart;
                if(!described){describeFailed++;continue;}
                if(block!=null){this.WriteCellProperties(block,slot,in this.cellFrames[slot]);}
                propertyTicks+=Stopwatch.GetTimestamp()-describeEnd;
                draws.Begin(objectToWorld,objectToCull,block);
                draws.Add(slot);
                drawn++;
                this.OnCellDrawn(slot,in this.cellFrames[slot]);
            }
            long prepareEnd=Stopwatch.GetTimestamp();
            double toMilliseconds=1000.0/Stopwatch.Frequency;
            this.LastSelectMilliseconds=(float)((selectEnd-selectStart)*toMilliseconds);
            this.LastFlushMilliseconds=(float)((flushEnd-selectEnd)*toMilliseconds);
            this.LastPrepareMilliseconds=(float)((prepareEnd-flushEnd)*toMilliseconds);
            this.LastProjectionScale=view.ProjectionScale;
            this.LastSelectFrame=Time.frameCount;
            this.LastNotReadyCells=notReady;this.LastDescribeFailedCells=describeFailed;
            this.LastDrawnCells=drawn;this.LastSkippedCells=skipped;
            this.LastDescribeMilliseconds=(float)(describeTicks*toMilliseconds);
            this.LastPropertiesMilliseconds=(float)(propertyTicks*toMilliseconds);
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
        /// Cell ごとの MaterialPropertyBlock を作るか(配置が MaterialPropertyBlock を使わなくても作る)。既定は true。
        /// fragment の shader が使う値は <see cref="WriteCellProperties"/> が書く。
        /// </summary>
        protected virtual bool UsesCellProperties=>true;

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
        public void SetContactRegions(IReadOnlyList<PlanetContactRegion> regions){
            this.contactRegions.Clear();
            if(regions!=null){this.contactRegions.AddRange(regions);}
            this.pinned.Clear();
            if(this.selector!=null){this.selector.ContactRegions=this.contactRegions;}
            for(int r=0;r<this.contactRegions.Count;r++){
                PlanetContactRegion region=this.contactRegions[r];
                foreach(PlanetCellKey key in PlanetCellLocator.KeysAround(in region.Point,region.Radius,region.Level,this.Radius)){this.pinned.Add(key);}
            }
        }

        public IReadOnlyList<PlanetContactRegion> ContactRegions=>this.contactRegions;
        /// <summary>接地の領域の Cell(<see cref="SetContactRegions"/>)がすべて生成済みか。</summary>
        public bool ContactRegionsReady{
            get{
                foreach(PlanetCellKey key in this.pinned){if(!this.IsReady(in key)){return false;}}
                return true;
            }
        }
        public int PinnedCells=>this.pinned.Count;

        // 接地の領域の Cell を、毎 frame 使ったことにし、無ければ生成を要求する(選択の外でも退避させない)。祖先は、子が割り当てられている間は退避されない。
        private void TouchPinned(){
            foreach(PlanetCellKey key in this.pinned){
                if(this.slotByKey.ContainsKey(key)){this.Touch(in key);}else{this.Request(in key,float.MaxValue*0.5f);}
            }
        }

        /// <summary>検証用。Cell が割り当てられている slot。</summary>
        protected bool TryGetSlotForDiagnostics(in PlanetCellKey key,out int slot){
            return this.slotByKey.TryGetValue(key,out slot);
        }

        /// <summary>slot が今割り当てられている Cell の世代(slot を別の Cell に使い直すと変わる。<see cref="OnSlotsGenerated"/> の readback の照合に使う)。</summary>
        protected int SlotVersion(int slot){
            return this.slotVersion[slot];
        }

        /// <summary>
        /// slot の頂点を生成する dispatch の直後(同じ command buffer)に呼ぶ。生成した頂点を使う後処理(縮約など)を記録する。
        /// shader は生成の compute で、_Slot などの値は slot のものが設定済み。既定では何もしない。
        /// </summary>
        protected virtual void RecordAfterCellGeneration(CommandBuffer commands,ComputeShader shader,GraphicsBuffer poolVertices,int slot){
        }

        /// <summary>検証用。生成済みの Cell の頂点(Cell の原点からの相対位置)と、Cell の中心の値を返す。</summary>
        public bool TryReadbackCellForDiagnostics(in PlanetCellKey key,out VirtualGeometryPackedVertex[] vertices,out PlanetCellFrame frame){
            vertices=null;frame=default;
            if(!this.slotByKey.TryGetValue(key,out int slot)||!this.IsReady(slot)){return false;}
            vertices=this.ReadbackSlotVerticesForDiagnostics(slot);frame=this.cellFrames[slot];
            return true;
        }

        public bool IsReady(in PlanetCellKey key){
            return this.slotByKey.TryGetValue(key,out int slot)&&this.IsReady(slot);
        }

        public void Request(in PlanetCellKey key,float priority){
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

        /// <summary>生成した slot の cluster の bounds を非同期で読み戻し、Cell の bounds にする(数 frame 後に届く)。</summary>
        protected override void OnSlotsGenerated(IReadOnlyList<int> slots){
            GraphicsBuffer bounds=this.ClusterBoundsBuffer;
            if(bounds==null||!SystemInfo.supportsAsyncGPUReadback){return;}
            int clusters=this.Layout.SlotClusterCount;
            for(int i=0;i<slots.Count;i++){
                int slot=slots[i];
                int version=this.slotVersion[slot];
                AsyncGPUReadback.Request(bounds,clusters*16,slot*clusters*16,request=>this.ReceiveBounds(request,slot,version));
            }
        }

        private void ReceiveBounds(AsyncGPUReadbackRequest request,int slot,int version){
            if(request.hasError||this==null||this.slotVersion==null||this.slotVersion[slot]!=version){return;}
            Unity.Collections.NativeArray<Vector4> data=request.GetData<Vector4>();
            Vector3 low=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue);
            Vector3 high=new Vector3(float.MinValue,float.MinValue,float.MinValue);
            for(int i=0;i<data.Length;i++){
                Vector4 cluster=data[i];
                Vector3 center=new Vector3(cluster.x,cluster.y,cluster.z);
                Vector3 extent=new Vector3(cluster.w,cluster.w,cluster.w);
                low=Vector3.Min(low,center-extent);high=Vector3.Max(high,center+extent);
            }
            // cluster の bounds は Cell の原点からの相対位置。選択もこの相対位置のまま使う(大きな惑星で float の原点を足さない)。
            Vector3 middle=(low+high)*0.5f;
            float boundsRadius=((high-low)*0.5f).magnitude;
            // 頂点に NaN や inf があると bounds も NaN になり、選択の比較がすべて偽になって細分化も culling もされなくなる。その Cell は解析的な bounds のままにする。
            if(float.IsNaN(boundsRadius)||float.IsInfinity(boundsRadius)||float.IsNaN(middle.x)||float.IsNaN(middle.y)||float.IsNaN(middle.z)){
                this.InvalidBounds++;
                return;
            }
            this.actualBounds[slot]=new Vector4(middle.x,middle.y,middle.z,boundsRadius);
            this.actualValid[slot]=true;
        }

        /// <summary>slot を最後に使った(要求・選択した) frame。生成を待つ slot の優先順位(新しいものから)に使う。</summary>
        protected int SlotTouchedFrame(int slot){return this.touchedFrame[slot];}

        public void Touch(in PlanetCellKey key){
            if(this.slotByKey.TryGetValue(key,out int slot)){this.touchedFrame[slot]=Time.frameCount;}
        }

        // 要求を優先度の高い順に slot へ割り当て、生成を予約する。1 frame に割り当てる数は生成予算の数倍まで。
        private void FlushRequests(){
            if(this.requests.Count==0||this.keyBySlot==null){return;}
            this.requestOrder.Clear();this.requestOrder.AddRange(this.requests);this.requests.Clear();
            this.requestOrder.Sort((a,b)=>b.Value.CompareTo(a.Value));
            int limit=this.GenerationBudget*4;
            for(int i=0;i<this.requestOrder.Count&&i<limit;i++){
                PlanetCellKey key=this.requestOrder[i].Key;
                if(this.slotByKey.ContainsKey(key)){continue;}
                PlanetCellFrame frame=this.selector.Frame(in key);
                if(!this.TryAllocateSlot(out int slot)){
                    if(!this.TryEvict()||!this.TryAllocateSlot(out slot)){
                        this.StarvedRequests+=this.requestOrder.Count-i;
                        break;
                    }
                }
                this.slotByKey.Add(key,slot);this.keyBySlot[slot]=key;this.used[slot]=true;this.touchedFrame[slot]=Time.frameCount;
                this.actualValid[slot]=false;this.slotVersion[slot]=++this.versionCounter;
                this.cellFrames[slot]=frame;
                this.RequestGeneration(slot);
            }
        }

        // 今 frame に使っておらず、子の slot も持たない Cell のうち、最も長く使っていないものを返す。root は返さない。
        private bool TryEvict(){
            int best=-1;int oldest=int.MaxValue;int frame=Time.frameCount;
            for(int slot=0;slot<this.used.Length;slot++){
                if(!this.used[slot]||this.touchedFrame[slot]>=frame){continue;}
                PlanetCellKey key=this.keyBySlot[slot];
                if(key.Level==0||this.HasAllocatedChild(in key)){continue;}
                if(this.touchedFrame[slot]<oldest){oldest=this.touchedFrame[slot];best=slot;}
            }
            if(best<0){return false;}
            this.slotByKey.Remove(this.keyBySlot[best]);this.used[best]=false;
            this.ReleaseSlot(best);
            this.Evictions++;
            return true;
        }

        private bool HasAllocatedChild(in PlanetCellKey key){
            if(key.Level>=PlanetCellCoordinate.Bits){return false;}
            for(int child=0;child<4;child++){
                if(this.slotByKey.ContainsKey(key.Child(child))){return true;}
            }
            return false;
        }

        /// <summary>生成の全 slot に共通の値を設定する(PlanetCell.hlsl の値は設定済み)。</summary>
        protected abstract void BindGeneration(CommandBuffer commands,ComputeShader shader,int kernel);

        /// <summary>Cell ごとの値を設定する(PlanetCell.hlsl の Cell ごとの値は設定済み)。</summary>
        protected abstract void BindCell(CommandBuffer commands,ComputeShader shader,int slot,in PlanetCellFrame frame);

        protected override void RecordGeneration(CommandBuffer commands,GraphicsBuffer poolVertices,IReadOnlyList<int> slots){
            if(this.generator==null){
                this.generator=Resources.Load<ComputeShader>(this.GeneratorResource);
                if(this.generator==null){throw new InvalidOperationException(this.GeneratorResource+".compute が見つかりません。");}
                this.kernel=this.generator.FindKernel("Generate");
            }
            VirtualGeometryGridLayout layout=this.Layout;
            ComputeShader shader=this.generator;
            commands.SetComputeIntParam(shader,"_CellQuads",layout.CellQuads);
            commands.SetComputeIntParam(shader,"_SlotVertexCount",layout.SlotVertexCount);
            commands.SetComputeIntParam(shader,"_GridVertexCount",layout.GridVertexCount);
            commands.SetComputeFloatParam(shader,"_Radius",this.Radius);
            commands.SetComputeBufferParam(shader,this.kernel,"_Vertices",poolVertices);
            this.BindGeneration(commands,shader,this.kernel);
            for(int i=0;i<slots.Count;i++){
                int slot=slots[i];
                PlanetCellKey key=this.keyBySlot[slot];
                PlanetCellFrame frame=this.cellFrames[slot];
                PlanetCellSelector.FaceRange(in key,out float s0,out float t0,out float size);
                commands.SetComputeIntParam(shader,"_Slot",slot);
                commands.SetComputeIntParam(shader,"_Face",key.Face);
                commands.SetComputeFloatParam(shader,"_QuadAngle",Mathf.PI*0.5f*MathF.Pow(2f,-key.Level)/layout.CellQuads);
                commands.SetComputeVectorParam(shader,"_CenterTangent",frame.ApproximateTangent);
                commands.SetComputeFloatParam(shader,"_HeightShift",frame.HeightShift);
                commands.SetComputeVectorParam(shader,"_FaceRange",new Vector4(s0,t0,size,0));
                commands.SetComputeFloatParam(shader,"_SkirtDepth",this.selector.SkirtDepth(key.Level));
                commands.SetComputeFloatParam(shader,"_QuadLength",this.selector.QuadArc(key.Level));
                this.BindCell(commands,shader,slot,in frame);
                commands.DispatchCompute(shader,this.kernel,(layout.SlotVertexCount+63)/64,1,1);
                this.RecordAfterCellGeneration(commands,shader,poolVertices,slot);
            }
        }
    }
}
