using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Unity.Profiling;

namespace VirtualizedGeometry{
    /// <summary>
    /// 手続きsourceのmeshを、通常VGのpage/pool/cull/drawへ接続する。groupごとにGameObjectを増やさない。
    /// Moon(汎用版)のMoonオブジェクトに付き、MoonStreamingSetupがgeometry producerと材質を設定する。
    /// Edit Mode でも動く(設定した側が Edit Mode で用意したときだけ描く。設定が無ければ何もしない)。
    /// </summary>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    public sealed partial class VirtualGeometryGeometryRenderer:MonoBehaviour,IVirtualGeometryDrawableProvider{
        private static readonly ProfilerMarker CutSelectMarker=new ProfilerMarker("VG.Provider.CutSelect");
        private static readonly ProfilerMarker TouchMarker=new ProfilerMarker("VG.Provider.TouchPublications");
        private static readonly ProfilerMarker PoolTickMarker=new ProfilerMarker("VG.Provider.PoolTick");
        private static readonly ProfilerMarker ReuseMarker=new ProfilerMarker("VG.Provider.Reuse");
        private IVirtualGeometryGeometrySource source;
        private VirtualGeometryGeometryPool pool;
        private Material material,resolved;
        private int pass=-1,lastTick=-1;
        private float targetPixels=4;
        private int maximumSelected=2304;
        private readonly Dictionary<Camera,CameraState> cameras=new Dictionary<Camera,CameraState>();
        private readonly Dictionary<Camera,string> unsupported=new Dictionary<Camera,string>();
        public string DrawError{get;private set;}
        public int DeepestSelectedLevel{get;private set;}=-1;
        public int SelectedCount{get;private set;}
        public int DrawnCount{get;private set;}
        public float LastProjectionScale{get;private set;}
        public float LastSelectMilliseconds{get;private set;}
        public float ResourceCreationCpuMilliseconds{get;private set;}
        public VirtualGeometryStreamingStatistics StreamingStatistics=>pool?.Statistics;
        public IVirtualGeometryGeometrySource Source=>source;
        public float TargetPixels=>targetPixels;
        /// <summary>描画の Feature が、この描画器の収集を呼んだ回数(Camera を問わない)。0 のままなら、使っている Renderer に VG の描画 Feature が無い。画面の外で何も描かれないときは増える。</summary>
        public int CollectCalls{get;private set;}
        public int PendingGeneration=>pool==null?0:pool.Statistics.Queued+pool.Statistics.Loading+pool.Statistics.Uploading;
        /// <summary>止まったカメラで、選択・公開・配置をやり直さずに前のフレームの結果を使い回した回数(Camera を問わない)。</summary>
        public int ReusedFrames{get;private set;}
        /// <summary>選択・公開・配置を全部やり直した回数(使い回せなかった回数)。Camera の種類ごと(診断用。<see cref="CameraType"/> の値を番号に使う)。</summary>
        public int RecomputedFrames(CameraType type)=>recomputed.TryGetValue(type,out int count)?count:0;
        /// <summary>使い回した回数。Camera の種類ごと(診断用)。</summary>
        public int ReusedFramesOf(CameraType type)=>reusedByType.TryGetValue(type,out int count)?count:0;
        private readonly Dictionary<CameraType,int> recomputed=new Dictionary<CameraType,int>(),reusedByType=new Dictionary<CameraType,int>();
        /// <summary>使い回せなかった理由ごとの回数(診断用。最初に当てはまった条件で数える)。</summary>
        public IReadOnlyDictionary<string,int> ReuseBlockers=>reuseBlockers;
        private readonly Dictionary<string,int> reuseBlockers=new Dictionary<string,int>();
        // 履歴が落ち着かなかった理由の細目(診断用): 見え方が前と同じか、常駐が前と同じか、前の選択で細かくした group が何個増えて何個減ったか。
        // 止まった地上でも NotStable が続き、選び直しを省けなかった(2026-11-22、300 フレームで 11 回しか使い回せなかった)ので、原因を分けるため。
        public long NotStableRefinedAdded{get;private set;}
        public long NotStableRefinedRemoved{get;private set;}
        private string NotStableReason(CameraState state,in VirtualGeometryGeometryView frame){
            NotStableRefinedAdded+=state.Cut.LastRefinedAdded;NotStableRefinedRemoved+=state.Cut.LastRefinedRemoved;
            bool sameView=source is IVirtualGeometryStableView stable&&stable.SameView(in state.LastView,in frame);
            bool sameResidency=state.LastResidencyVersion==pool.ResidencyVersion;
            // 毎回文字列をつなげると、選び直すフレームごとに確保が出るので、決まった文字列から選ぶ。
            return NotStableReasons[(sameView?4:0)+(sameResidency?2:0)+(state.Cut.LastCapped?1:0)];
        }
        private static readonly string[] NotStableReasons={
            "NotStable/Moved/ResidencyChanged","NotStable/Moved/ResidencyChanged/Capped","NotStable/Moved/SameResidency","NotStable/Moved/SameResidency/Capped",
            "NotStable/SameView/ResidencyChanged","NotStable/SameView/ResidencyChanged/Capped","NotStable/SameView/SameResidency","NotStable/SameView/SameResidency/Capped",
        };
        private void Block(string reason){reuseBlockers.TryGetValue(reason,out int count);reuseBlockers[reason]=count+1;}
        public IReadOnlyList<int> SelectedForCamera(Camera camera)=>camera!=null&&cameras.TryGetValue(camera,out var state)?(state.Publication!=null?state.PublishedVisible:state.Cut.Selected):Array.Empty<int>();
        public bool IsReady(int id)=>pool!=null&&pool.IsReady(id);
        public void Request(int id,float priority){pool?.Request(id,priority);}
        private sealed partial class CameraState{
            public readonly VirtualGeometryGeometryCut Cut=new VirtualGeometryGeometryCut();
            public readonly List<Drawable> Items=new List<Drawable>();
            public int Alive,Frame=-1;public Matrix4x4 Projection;public Vector3 Position;
            // 前のフレームの結果を使い回せるか(全部をやり直したときの見え方と読み込み状態の版。途中で欠けた group があれば使い回さない)。
            public bool CanReuse,Incomplete;public VirtualGeometryGeometryView LastView;public int LastResidencyVersion;
        }
        private sealed class Drawable:IVirtualGeometryDrawable{
            private readonly VirtualGeometryGeometryRenderer owner;
            public readonly MaterialPropertyBlock Properties=new MaterialPropertyBlock();
            public VirtualGeometryDrawPlacement Placement;
            public bool Active;
            public VirtualGeometryGpuPage DrawPage;
            public Drawable(VirtualGeometryGeometryRenderer owner){this.owner=owner;}
            public bool IsAlive=>Active&&owner!=null&&owner.isActiveAndEnabled&&owner.pool!=null;
            public int Layer=>owner.gameObject.layer;
            public bool EnableFrustumCulling=>true;
            public bool EnableOcclusionCulling=>false;
            public float LodErrorThresholdPixels=>owner.targetPixels;
            public float LodHysteresis=>0.1f;
            public VirtualGeometryDebugView DebugView=>VirtualGeometryDebugView.None;
            public bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage page){page=DrawPage??owner.pool?.Page;return IsAlive&&page!=null;}
            public bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] planes,out VirtualGeometryDrawPlacement placement){placement=Placement;return IsAlive;}
            public bool TryResolveDrawMaterial(int slot,out Material material,out int pass){material=owner.resolved;pass=owner.pass;return slot==0&&material!=null&&pass>=0;}
            public void MarkVirtualDrawn(){}
        }
        public void Configure(IVirtualGeometryGeometrySource geometry,Material material,int capacity,float pixels,long cpuBytes=128L*1024*1024,int workers=6,int maximumDrawGroups=2304){
            Release();this.source=geometry??throw new ArgumentNullException(nameof(geometry));this.material=material;this.targetPixels=pixels;this.maximumSelected=Math.Min(capacity,Math.Max(geometry.Roots.Count,maximumDrawGroups));
            long creationStarted=Stopwatch.GetTimestamp();
            try{this.pool=new VirtualGeometryGeometryPool(geometry,capacity,cpuBytes,Application.platform==RuntimePlatform.WebGLPlayer?1:workers);ResourceCreationCpuMilliseconds=(float)((Stopwatch.GetTimestamp()-creationStarted)*1000.0/Stopwatch.Frequency);}
            catch{geometry.Dispose();this.source=null;throw;}
            VirtualGeometryDrawableProviders.Add(this);VirtualGeometryFrameClock.AddEditModeTick(EditModeTick);
        }
        // Edit Mode では Unity の Update が回る保証が無いので、Editor の更新からも同じ処理を呼ぶ(VirtualGeometryFrameClock)。同じ番号の二度目は飛ばす。
        private Action editModeTick;
        private Action EditModeTick=>editModeTick??=Update;
        private void Update(){
            int frameNumber=VirtualGeometryFrameClock.Current;
            if(pool==null||lastTick==frameNumber){return;}lastTick=frameNumber;
            if(source.Epoch!=pool.SourceEpoch){DrawError="The geometry source epoch changed. Configure a new source instance to drain and replace its GPU pool.";return;}
            using(TouchMarker.Auto()){TouchPublications();}
            if(source is IVirtualGeometryProtectedGroups protection){foreach(int id in protection.ProtectedGroups){pool.Request(id,float.MaxValue*0.5f);pool.Touch(id,float.MaxValue*0.5f);}}
            using(PoolTickMarker.Auto()){pool.Tick(frameNumber);}
        }
        private void OnEnable(){if(pool!=null){VirtualGeometryDrawableProviders.Add(this);VirtualGeometryFrameClock.AddEditModeTick(EditModeTick);}}
        private void OnDisable(){Release();}
        /// <summary>設定した形と GPU の資源を手放す(Edit Mode の片付けで、設定した側が呼ぶ)。もう一度 <see cref="Configure"/> するまで描かない。</summary>
        public void ReleaseGeometry(){Release();}
        private void Release(){
            VirtualGeometryDrawableProviders.Remove(this);VirtualGeometryFrameClock.RemoveEditModeTick(EditModeTick);
            foreach(var camera in cameras.Values){foreach(var item in camera.Items){item.Active=false;}}
            DisposePublications();
            cameras.Clear();unsupported.Clear();pool?.Dispose();pool=null;source=null;lastTick=-1;
        }
        void IVirtualGeometryDrawableProvider.SetCameraSupport(Camera camera,string reason){if(camera!=null){unsupported[camera]=reason;}}
        void IVirtualGeometryDrawableProvider.CollectDrawables(Camera camera,in VirtualGeometryClusterView view,List<IVirtualGeometryDrawable> output){
            if(pool==null||source==null||pool.Failed||camera==null){return;}
            CollectCalls++;
            if(source.Epoch!=pool.SourceEpoch){DrawError="The geometry source epoch changed. Configure a new source instance to drain and replace its GPU pool.";return;}
            if(unsupported.TryGetValue(camera,out string error)&&error!=null){DrawError=error;return;}
            if(!VirtualGeometryMaterials.TryResolveSource(material,out resolved,out pass,out string reason)){DrawError=reason;return;}
            if(!cameras.TryGetValue(camera,out CameraState state)){state=new CameraState();cameras.Add(camera,state);}
            int frameNumber=VirtualGeometryFrameClock.Current;
            if(state.Frame==frameNumber&&state.Projection==view.ViewProjection&&state.Position==view.CameraPosition){
                for(int i=0;i<state.Alive;i++){output.Add(state.Items[i]);}return;
            }
            if(!source.TryBeginFrame(in view,this.transform,out VirtualGeometryGeometryView frame)){state.CanReuse=false;return;}
            // Game のカメラが前のフレームと同じ見え方なら、止まっているとみなして、同時に作る数を増やす(動き出したら戻す)。
            if(camera.cameraType==CameraType.Game){pool.SetStillCamera(state.CanReuse&&source is IVirtualGeometryStableView still&&still.SameView(in state.LastView,in frame));}
            // 止まったカメラ: 見え方も読み込み状態も前に全部をやり直したときと同じで、選択の履歴が落ち着いていて途中の公開も無いなら、選択・公開・配置の結果は変わらない。
            // 前の結果をそのまま出し、常駐の印(Request・Touch)だけ出し直す。止まっていても毎フレーム約 26 ms かかっていた(2026-11-21、Earth の FlightCpuBreakdown)。
            if(state.CanReuse&&!state.Incomplete&&state.Cut.Stable&&state.PendingPublication==null&&state.LastResidencyVersion==pool.ResidencyVersion&&
               source is IVirtualGeometryStableView stable&&stable.SameView(in state.LastView,in frame)){
                using(ReuseMarker.Auto()){state.Cut.Replay(pool);}
                for(int i=0;i<state.Alive;i++){output.Add(state.Items[i]);}
                state.Frame=frameNumber;state.Projection=view.ViewProjection;state.Position=view.CameraPosition;ReusedFrames++;
                reusedByType.TryGetValue(camera.cameraType,out int reusedCount);reusedByType[camera.cameraType]=reusedCount+1;
                return;
            }
            recomputed.TryGetValue(camera.cameraType,out int recomputedCount);recomputed[camera.cameraType]=recomputedCount+1;
            Block((!state.CanReuse?"FirstOrFailed":state.Incomplete?"Incomplete":!state.Cut.Stable?NotStableReason(state,in frame):state.PendingPublication!=null?"PendingPublication":
                state.LastResidencyVersion!=pool.ResidencyVersion?"ResidencyChanged":!(source is IVirtualGeometryStableView)?"NoStableView":"ViewChanged"));
            state.CanReuse=false;
            long started=Stopwatch.GetTimestamp();
            using(CutSelectMarker.Auto()){state.Cut.Select(source,in frame,pool,targetPixels,0.1f,this.maximumSelected);}
            if(pool.Connected!=null&&source is IVirtualGeometryConnectedMeshSource connected){
                CollectConnected(camera,state,in frame,connected,output,started);
                // 同じフレームの 2 回目(先に深度を書く段のあとの通常の段など)を使い回すための比較は、来た見え方の投影・位置で行う。
                // 以前は公開の経路が cull 空間の投影・位置で上書きしていて一致せず、同じ見え方でも毎フレーム 2 回ずつ全部をやり直していた(2026-11-21)。
                state.Projection=view.ViewProjection;state.Position=view.CameraPosition;
                state.LastView=frame;state.LastResidencyVersion=pool.ResidencyVersion;state.CanReuse=true;
                return;
            }
            int used=0,deepest=-1;state.Incomplete=false;
            foreach(int id in state.Cut.Selected){
                if(!pool.IsReady(id)){state.Incomplete=true;continue;}
                if(used==state.Items.Count){state.Items.Add(new Drawable(this));}
                Drawable drawable=state.Items[used];
                if(!source.TryPlace(id,in frame,drawable.Properties,out VirtualGeometryInstancePose pose)){state.Incomplete=true;continue;}
                var placed=new VirtualGeometryDrawPlacement{ObjectToWorld=pose.ObjectToWorld,ObjectToCull=pose.ObjectToCull,
                    CameraPosition=pose.CullSpace.CameraPosition,ViewProjection=pose.CullSpace.ViewProjection,Planes=pose.CullSpace.Planes,
                    NearPlane=pose.CullSpace.NearPlane,MaximumScale=frame.Scale,OcclusionAllowed=pose.CullSpace.OcclusionAllowed,
                    Properties=drawable.Properties,VertexBase=pool.Slot(id)*source.Topology.Vertices.Length,BoundsBase=pool.Slot(id)};
                drawable.Placement=placed;drawable.Active=true;output.Add(drawable);used++;
                deepest=Math.Max(deepest,source.Describe(id).DetailLevel);
            }
            for(int i=used;i<state.Alive;i++){state.Items[i].Active=false;}
            state.Alive=used;state.Frame=frameNumber;state.Projection=view.ViewProjection;state.Position=view.CameraPosition;
            pool.Page.RequireVisibleIndexBudget(this,checked(used*pool.Page.VisibleIndexCapacity),128*1024*1024/4);
            LastSelectMilliseconds=(float)((Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency);
            DeepestSelectedLevel=deepest;SelectedCount=state.Cut.Selected.Count;DrawnCount=used;LastProjectionScale=view.ProjectionScale;DrawError=null;
            state.LastView=frame;state.LastResidencyVersion=pool.ResidencyVersion;state.CanReuse=true;
        }
    }
}
