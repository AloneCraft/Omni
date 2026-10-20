using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>
    /// 平らな地面の Layer。一辺 <see cref="Extent"/> の正方形の平面(局所座標の XZ、原点が正方形の中心、法線 +Y)を、
    /// 球と同じ Cell の四分木(<see cref="PlanetCellSelector.CreatePlane"/>)で分け、選んだ Cell ごとに、共有の単位格子(<see cref="PlanarGridPage"/>)の instance を
    /// メッシュ版 VG の描画(<see cref="VirtualGeometryRenderFeature"/>)へ渡す。Cell の頂点は単位格子に Cell の大きさを掛けたもの(<see cref="VirtualGeometryDrawPlacement.VertexScale"/>)で、
    /// 頂点を Cell ごとに生成・保持しない(高さを持つ地形は、頂点を Cell ごとに持つ形を別に作る。docs の R4 設計)。
    /// Cell の原点は Logical で正確に求め(<see cref="PlanetCellFrame.TryCreatePlane"/>)、頂点は Cell の原点からの相対位置なので、
    /// 平面が大きくても(Extent が 2^25 m でも)、Cell の中の頂点の精度は Cell の大きさに比例する。
    /// 置く空間は <see cref="IPlanetPlacement"/>(OnEnable の時に同じ GameObject にある実装。無い、または無効なら Unity の world 空間)。
    /// 材質は .vgshader 由来の VG pass を持つもの。単位格子の uv は Cell ごとに [0,1] で、Cell の面上の位置にはならない(shader が頂点の uv を使わない前提)。
    /// </summary>
    [ExecuteAlways]
    public sealed class PlanarTerrainSource:MonoBehaviour,IPlanetCellResidency,IVirtualGeometryDrawableProvider,global::Omni.Logical.INavigationBoundsSource{
        /// <summary>既定の一辺(2^25 m。float で quad の長さまで正確に表せる 2 のべき乗)。</summary>
        public const float DefaultExtent=33554432f;
        public const int CellQuads=PlanetLayerSource.CellQuads;
        /// <summary>選べる最大の階層。Cell の中心の値を Logical で正確に作れる範囲(<see cref="PlanetCellFrame.MaximumLevel"/>)。</summary>
        public const int GpuMaximumLevel=PlanetCellFrame.MaximumLevel;
        private static readonly int PlanetCellUpId=Shader.PropertyToID("_PlanetCellUp");
        private static readonly int PlanetCellQuadId=Shader.PropertyToID("_PlanetCellQuad");
        private static readonly int PlanetCellRefId=Shader.PropertyToID("_PlanetCellRef");
        // 使わなくなった Cell の値(Logical の frame)を捨てるまでの frame 数と、掃除の間隔。
        private const int FrameKeepFrames=240;
        private const int FrameSweepInterval=120;

        [SerializeField] private Material material;
        [SerializeField,Min(1)] private float extent=DefaultExtent;
        [SerializeField,Min(0.1f)] private float targetPixels=2;
        [SerializeField,Range(0,0.5f)] private float hysteresis=0.1f;
        [SerializeField,Range(0,GpuMaximumLevel)] private int maximumLevel=16;
        [SerializeField,Min(0)] private float skirtQuads=2;
        [SerializeField] private bool horizonCulling=true;
        // 1 回の選択で選ぶ Cell の数の上限は、この数の <see cref="SelectedCellBudgetFraction"/>(従来の pool の大きさと同じ意味。選択の設定の互換のため残している)。
        [SerializeField,Min(1)] private int poolCapacity=1024;
        [SerializeField] private bool enableFrustumCulling=true;
        [SerializeField] private bool enableOcclusionCulling=true;

        /// <summary>1 回の選択で選ぶ Cell の数の上限を、<c>poolCapacity</c> のこの割合にする。</summary>
        public const float SelectedCellBudgetFraction=PlanetLayerSource.SelectedCellBudgetFraction;

        private PlanetCellSelector selector;
        private IPlanetPlacement placement;
        private readonly StandardPlanetPlacement standardPlacement=new StandardPlanetPlacement();
        private VirtualGeometryReferenceCache<VirtualGeometryGpuPage>.Lease pageLease;
        private string lastError;
        private LogicalVector3 referencePoint;
        private bool hasReference;
        private readonly Dictionary<Camera,CameraState> cameras=new Dictionary<Camera,CameraState>();
        private readonly Dictionary<PlanetCellKey,CellFrameEntry> cellFrames=new Dictionary<PlanetCellKey,CellFrameEntry>();
        private readonly List<PlanetCellKey> expiredKeys=new List<PlanetCellKey>();
        private readonly List<Camera> expiredCameras=new List<Camera>();
        private Material resolvedMaterial;
        private int resolvedPass=-1;
        private int lastSweepFrame;

        private bool PageReady=>this.pageLease!=null&&this.pageLease.IsValid;

        private struct CellFrameEntry{public PlanetCellFrame Frame;public int LastFrame;}

        /// <summary>camera ごとの選択の履歴と、描く Cell の instance(slot の割り当てが frame をまたいで残るよう、同じ object を使い回す)。</summary>
        private sealed class CameraState{
            public HashSet<PlanetCellKey> History=new HashSet<PlanetCellKey>();
            public HashSet<PlanetCellKey> Scratch=new HashSet<PlanetCellKey>();
            public readonly List<PlanetCellKey> Output=new List<PlanetCellKey>();
            public readonly List<Cell> Cells=new List<Cell>();
            public int Alive;
        }

        /// <summary>描く Cell 1 つ(共有の単位格子の instance)。選択の frame ごとに、配置と値を書いて渡す。</summary>
        private sealed class Cell:IVirtualGeometryDrawable{
            private readonly PlanarTerrainSource owner;
            public readonly MaterialPropertyBlock Block=new MaterialPropertyBlock();
            public VirtualGeometryDrawPlacement Placed;
            public bool Active;
            public Cell(PlanarTerrainSource owner){this.owner=owner;}
            public bool IsAlive=>this.Active&&this.owner!=null;
            public int Layer=>this.owner.gameObject.layer;
            public bool EnableFrustumCulling=>this.owner.enableFrustumCulling;
            public bool EnableOcclusionCulling=>this.owner.enableOcclusionCulling;
            public float LodErrorThresholdPixels=>1f;
            public float LodHysteresis=>0.1f;
            public VirtualGeometryDebugView DebugView=>VirtualGeometryDebugView.None;
            public bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage page){
                page=null;
                if(!this.IsAlive||!this.owner.PageReady){return false;}
                page=this.owner.pageLease.Value;return true;
            }
            public bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] cameraPlanes,out VirtualGeometryDrawPlacement placement){
                placement=this.Placed;return this.IsAlive;
            }
            public bool TryResolveDrawMaterial(int slot,out Material material,out int pass){
                material=this.owner.resolvedMaterial;pass=this.owner.resolvedPass;
                return slot==0&&material!=null&&pass>=0;
            }
            public void MarkVirtualDrawn(){}
        }

        /// <summary>平面の一辺(m)。</summary>
        public float Extent=>this.extent;
        public Material Material{get=>this.material;set=>this.material=value;}
        public bool EnableFrustumCulling{get=>this.enableFrustumCulling;set=>this.enableFrustumCulling=value;}
        public bool EnableOcclusionCulling{get=>this.enableOcclusionCulling;set=>this.enableOcclusionCulling=value;}
        public float TargetPixels{get=>this.targetPixels;set{this.targetPixels=value;if(this.selector!=null){this.selector.TargetPixels=value;}}}
        public int MaximumLevel=>this.maximumLevel;
        public PlanetCellSelector Selector=>this.selector;
        /// <summary>直近の選択で選んだ Cell(最後に選択した camera の分)。</summary>
        public IReadOnlyList<PlanetCellKey> LastSelected=>this.lastOutput;
        private IReadOnlyList<PlanetCellKey> lastOutput=System.Array.Empty<PlanetCellKey>();
        /// <summary>この GameObject に有効な配置が無く、Unity の world 空間の既定の配置を使っているか(診断用。選択の frame ごとに決まる)。</summary>
        public bool UsesStandardPlacement{get;private set;}=true;
        /// <summary>共有の単位格子の準備が失敗した理由(正常なら null)。</summary>
        public string LastError=>this.lastError;
        /// <summary>頂点を Cell ごとに生成しないので、待つ生成は常に 0(診断用の互換)。</summary>
        public int PendingGeneration=>0;
        /// <summary>直近の選択で、描けなかった Cell の数(配置を作れなかった Cell。単位格子は常に準備済み)。</summary>
        public int LastNotReadyCells{get;private set;}
        public int LastDescribeFailedCells{get;private set;}
        public int LastDrawnCells{get;private set;}
        public int LastSelectFrame{get;private set;}
        public float LastSelectMilliseconds{get;private set;}
        public float LastPrepareMilliseconds{get;private set;}
        public float LastProjectionScale{get;private set;}

        /// <summary>直近の選択の、階層ごとの数（"階層:数" をコンマで）。</summary>
        public string DescribeSelectedLevels(){
            var levels=new SortedDictionary<int,int>();
            for(int i=0;i<this.lastOutput.Count;i++){levels.TryGetValue(this.lastOutput[i].Level,out int count);levels[this.lastOutput[i].Level]=count+1;}
            var text=new System.Text.StringBuilder();
            foreach(var pair in levels){if(text.Length>0){text.Append(',');}text.Append(pair.Key).Append(':').Append(pair.Value);}
            return text.ToString();
        }

        /// <summary>形の設定を変える。有効なまま変えた場合は無効化して作り直す。</summary>
        public void Configure(float extent,int maximumLevel,float targetPixels){
            this.extent=extent;
            this.maximumLevel=Mathf.Clamp(maximumLevel,0,GpuMaximumLevel);this.targetPixels=targetPixels;
            if(this.isActiveAndEnabled){this.OnDisable();this.OnEnable();}
        }

        /// <summary>
        /// 基準点(平面のローカル座標、Logical)を決める。shader は Cell の原点からの差を、基準点からの差(_PlanetCellRef)として受け取れる。
        /// 基準点の近くの模様(目盛りなど)を、面の大きさによらず mm の精度で描くために使う。
        /// </summary>
        public void SetReferencePoint(in LogicalVector3 planeLocalPoint){
            this.referencePoint=planeLocalPoint;this.hasReference=true;
        }

        public void ClearReferencePoint(){
            this.hasReference=false;
        }

        /// <summary>
        /// 検証用。camera の選択 batch が直近に数えた GPU cull の結果(全 Cell の合計)を非同期で読む。値は候補・Frustum 棄却・HZB 棄却・可視の cluster 数と、残り 2 つ(index の数、draw 数、この形式では 0)。
        /// 読めなければ null を渡す。
        /// </summary>
        public void RequestCullReadbackForDiagnostics(Camera camera,System.Action<uint[]> callback){
            VirtualGeometrySelectionBatch batch=this.PageReady?this.pageLease.Value.GetBatch(camera,false):null;
            GraphicsBuffer statistics=batch?.CullingStatisticsBuffer;
            if(statistics==null||!SystemInfo.supportsAsyncGPUReadback){callback(null);return;}
            AsyncGPUReadback.Request(statistics,request=>{
                if(request.hasError){callback(null);return;}
                Unity.Collections.NativeArray<uint> data=request.GetData<uint>();
                var sums=new uint[6];
                for(int i=0;i+3<data.Length;i+=4){sums[0]+=data[i];sums[1]+=data[i+1];sums[2]+=data[i+2];sums[3]+=data[i+3];}
                callback(sums);
            });
        }

        /// <summary>局所座標の XZ に一辺 <see cref="Extent"/> の正方形(原点が中心)。高さは 0。</summary>
        public bool TryGetNavigationLocalBounds(out Bounds localBounds){
            localBounds=new Bounds(Vector3.zero,new Vector3(this.extent,0f,this.extent));
            return this.extent>0f&&!float.IsNaN(this.extent)&&!float.IsInfinity(this.extent);
        }

        private void OnEnable(){
            this.selector=PlanetCellSelector.CreatePlane(this.extent,0f,CellQuads,Mathf.Min(this.maximumLevel,GpuMaximumLevel),this.skirtQuads);
            this.selector.TargetPixels=this.targetPixels;this.selector.Hysteresis=this.hysteresis;
            this.selector.MaximumSelectedCells=Mathf.Max(16,(int)(this.poolCapacity*SelectedCellBudgetFraction));
            // 無効な配置(Behaviour)は使わない。isActiveAndEnabled ではなく enabled を見る: 同じ GameObject の起動中は、後の順番の component の isActiveAndEnabled が(有効でも)まだ false で、有効な配置を外してしまう。
            IPlanetPlacement found=this.GetComponent<IPlanetPlacement>();
            this.placement=found is Behaviour behaviour&&!behaviour.enabled?null:found;
            VirtualGeometryDrawableProviders.Add(this);
        }

        private void OnDisable(){
            VirtualGeometryDrawableProviders.Remove(this);
            foreach(CameraState state in this.cameras.Values){
                for(int i=0;i<state.Cells.Count;i++){state.Cells[i].Active=false;}
            }
            this.cameras.Clear();this.cellFrames.Clear();
            this.pageLease?.Dispose();this.pageLease=null;
            this.selector=null;this.placement=null;this.resolvedMaterial=null;this.resolvedPass=-1;
        }

        // ---- 選択の frame の組み立て(VG の描画が camera ごとに呼ぶ) ----
        void IVirtualGeometryDrawableProvider.CollectDrawables(Camera camera,in VirtualGeometryClusterView view,List<IVirtualGeometryDrawable> output){
            if(this.selector==null||camera==null){return;}
            if(!this.TryPreparePage()){return;}
            IPlanetPlacement current=this.placement;
            if(current is Behaviour behaviour&&(behaviour==null||!behaviour.isActiveAndEnabled)){current=null;}
            this.UsesStandardPlacement=current==null;
            if(current==null){current=this.standardPlacement;}
            if(!current.TryBeginFrame(in view,this.transform,out PlanetPlacementFrame frame)){return;}
            if(!this.cameras.TryGetValue(camera,out CameraState state)){state=new CameraState();this.cameras.Add(camera,state);}
            var selectionView=new PlanetSelectionView(in frame.CameraLocal,this.selector.LogicalRadius,frame.LocalToCull,frame.CameraCull,frame.LocalToCullScale,
                frame.CullSpace.Planes,view.ProjectionScale,frame.CullSpace.NearPlane,view.Orthographic,this.horizonCulling);
            long selectStart=Stopwatch.GetTimestamp();
            this.selector.Select(in selectionView,this,state.History,state.Output,state.Scratch);
            // 今回の細分化を次の frame の履歴にする(2つの集合を入れ替えて使い回す)。
            HashSet<PlanetCellKey> refined=state.Scratch;state.Scratch=state.History;state.History=refined;
            long selectEnd=Stopwatch.GetTimestamp();
            int frameCount=Time.frameCount;
            int used=0;int describeFailed=0;
            for(int i=0;i<state.Output.Count;i++){
                PlanetCellKey key=state.Output[i];
                if(!this.cellFrames.TryGetValue(key,out CellFrameEntry entry)){entry.Frame=this.selector.Frame(in key);}
                entry.LastFrame=frameCount;this.cellFrames[key]=entry;
                if(used==state.Cells.Count){state.Cells.Add(new Cell(this));}
                Cell cell=state.Cells[used];
                if(!this.TryDescribe(current,in frame,in entry.Frame,cell)){describeFailed++;continue;}
                cell.Active=true;used++;
                output.Add(cell);
            }
            for(int i=used;i<state.Alive;i++){state.Cells[i].Active=false;}
            state.Alive=used;
            long prepareEnd=Stopwatch.GetTimestamp();
            double toMilliseconds=1000.0/Stopwatch.Frequency;
            this.lastOutput=state.Output;
            this.LastSelectMilliseconds=(float)((selectEnd-selectStart)*toMilliseconds);
            this.LastPrepareMilliseconds=(float)((prepareEnd-selectEnd)*toMilliseconds);
            this.LastProjectionScale=view.ProjectionScale;
            this.LastSelectFrame=frameCount;
            this.LastDrawnCells=used;this.LastNotReadyCells=describeFailed;this.LastDescribeFailedCells=describeFailed;
            if(frameCount-this.lastSweepFrame>=FrameSweepInterval){this.lastSweepFrame=frameCount;this.Sweep(frameCount);}
        }

        // 共有の単位格子と材質を準備する。描けなければ false(理由は LastError)。
        private bool TryPreparePage(){
            if(!VirtualGeometryMaterials.TryResolveSource(this.material,out this.resolvedMaterial,out this.resolvedPass,out string reason)){
                this.lastError=reason;this.resolvedMaterial=null;this.resolvedPass=-1;return false;
            }
            if(!this.PageReady){
                try{this.pageLease=PlanarGridPage.Acquire();}
                catch(System.Exception error){this.lastError=error.Message;return false;}
            }
            this.lastError=null;
            return true;
        }

        // Cell の配置と値を書く。置けなければ false(この Cell を描かない)。
        private bool TryDescribe(IPlanetPlacement current,in PlanetPlacementFrame frame,in PlanetCellFrame cellFrame,Cell cell){
            MaterialPropertyBlock block=cell.Block;
            if(!current.Describe(in frame,in cellFrame,out Matrix4x4 objectToWorld,out Matrix4x4 objectToCull,block)){return false;}
            int level=cellFrame.Key.Level;
            float quad=this.selector.QuadArc(level);
            block.SetVector(PlanetCellUpId,new Vector4(0,1,0,0));
            block.SetVector(PlanetCellQuadId,new Vector4(quad,0,0,0));
            Vector4 reference=Vector4.zero;
            if(this.hasReference&&LogicalVector3.TrySubtract(cellFrame.Origin,this.referencePoint,out LogicalVector3 difference)&&difference.TryToFloat3(out Unity.Mathematics.float3 value)){
                reference=new Vector4(value.x,value.y,value.z,1f);
            }
            block.SetVector(PlanetCellRefId,reference);
            // 単位格子([-0.5,0.5]² と skirt の y=-1)に、Cell の一辺と skirt の深さを掛ける。cull の行列にも同じ倍率を含める(描画の行列は回転と平行移動だけのまま)。
            float side=CellQuads*quad;
            Vector3 scale=new Vector3(side,this.selector.SkirtDepth(level),side);
            Matrix4x4 cull=objectToCull*Matrix4x4.Scale(scale);
            VirtualGeometryDrawPlacement placed=default;
            placed.ObjectToWorld=objectToWorld;placed.ObjectToCull=cull;
            placed.CameraPosition=frame.CullSpace.CameraPosition;placed.ViewProjection=frame.CullSpace.ViewProjection;
            placed.Planes=frame.CullSpace.Planes;placed.NearPlane=frame.CullSpace.NearPlane;
            placed.MaximumScale=MaximumScaleOf(cull);placed.OcclusionAllowed=frame.CullSpace.OcclusionAllowed;
            placed.Properties=block;placed.VertexScale=scale;
            cell.Placed=placed;
            return true;
        }

        private static float MaximumScaleOf(Matrix4x4 matrix){
            float x=new Vector3(matrix.m00,matrix.m10,matrix.m20).magnitude;
            float y=new Vector3(matrix.m01,matrix.m11,matrix.m21).magnitude;
            float z=new Vector3(matrix.m02,matrix.m12,matrix.m22).magnitude;
            return Mathf.Max(x,Mathf.Max(y,z));
        }

        // しばらく使っていない Cell の値と、破棄された camera の状態を捨てる。
        private void Sweep(int frameCount){
            this.expiredKeys.Clear();
            foreach(KeyValuePair<PlanetCellKey,CellFrameEntry> pair in this.cellFrames){
                if(frameCount-pair.Value.LastFrame>FrameKeepFrames){this.expiredKeys.Add(pair.Key);}
            }
            for(int i=0;i<this.expiredKeys.Count;i++){this.cellFrames.Remove(this.expiredKeys[i]);}
            this.expiredCameras.Clear();
            foreach(Camera camera in this.cameras.Keys){if(camera==null){this.expiredCameras.Add(camera);}}
            for(int i=0;i<this.expiredCameras.Count;i++){
                CameraState state=this.cameras[this.expiredCameras[i]];
                for(int c=0;c<state.Cells.Count;c++){state.Cells[c].Active=false;}
                this.cameras.Remove(this.expiredCameras[i]);
            }
        }

        // ---- IPlanetCellResidency: 頂点を Cell ごとに持たないので、どの Cell も常に描ける ----
        bool IPlanetCellResidency.IsReady(in PlanetCellKey key)=>true;
        void IPlanetCellResidency.Request(in PlanetCellKey key,float priority){}
        void IPlanetCellResidency.Touch(in PlanetCellKey key){}
        bool IPlanetCellResidency.TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
            offset=default;radius=0f;return false;
        }
    }
}
