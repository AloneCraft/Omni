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
        public int PendingGeneration=>pool==null?0:pool.Statistics.Queued+pool.Statistics.Loading+pool.Statistics.Uploading;
        public IReadOnlyList<int> SelectedForCamera(Camera camera)=>camera!=null&&cameras.TryGetValue(camera,out var state)?(state.Publication!=null?state.PublishedVisible:state.Cut.Selected):Array.Empty<int>();
        public bool IsReady(int id)=>pool!=null&&pool.IsReady(id);
        public void Request(int id,float priority){pool?.Request(id,priority);}
        private sealed partial class CameraState{
            public readonly VirtualGeometryGeometryCut Cut=new VirtualGeometryGeometryCut();
            public readonly List<Drawable> Items=new List<Drawable>();
            public int Alive,Frame=-1;public Matrix4x4 Projection;public Vector3 Position;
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
            VirtualGeometryDrawableProviders.Add(this);
        }
        private void Update(){
            if(pool==null||lastTick==Time.frameCount){return;}lastTick=Time.frameCount;
            if(source.Epoch!=pool.SourceEpoch){DrawError="The geometry source epoch changed. Configure a new source instance to drain and replace its GPU pool.";return;}
            TouchPublications();
            if(source is IVirtualGeometryProtectedGroups protection){foreach(int id in protection.ProtectedGroups){pool.Request(id,float.MaxValue*0.5f);pool.Touch(id,float.MaxValue*0.5f);}}
            pool.Tick(Time.frameCount);
        }
        private void OnEnable(){if(pool!=null){VirtualGeometryDrawableProviders.Add(this);}}
        private void OnDisable(){Release();}
        /// <summary>設定した形と GPU の資源を手放す(Edit Mode の片付けで、設定した側が呼ぶ)。もう一度 <see cref="Configure"/> するまで描かない。</summary>
        public void ReleaseGeometry(){Release();}
        private void Release(){
            VirtualGeometryDrawableProviders.Remove(this);
            foreach(var camera in cameras.Values){foreach(var item in camera.Items){item.Active=false;}}
            DisposePublications();
            cameras.Clear();unsupported.Clear();pool?.Dispose();pool=null;source=null;lastTick=-1;
        }
        void IVirtualGeometryDrawableProvider.SetCameraSupport(Camera camera,string reason){if(camera!=null){unsupported[camera]=reason;}}
        void IVirtualGeometryDrawableProvider.CollectDrawables(Camera camera,in VirtualGeometryClusterView view,List<IVirtualGeometryDrawable> output){
            if(pool==null||source==null||pool.Failed||camera==null){return;}
            if(source.Epoch!=pool.SourceEpoch){DrawError="The geometry source epoch changed. Configure a new source instance to drain and replace its GPU pool.";return;}
            if(unsupported.TryGetValue(camera,out string error)&&error!=null){DrawError=error;return;}
            if(!VirtualGeometryMaterials.TryResolveSource(material,out resolved,out pass,out string reason)){DrawError=reason;return;}
            if(!cameras.TryGetValue(camera,out CameraState state)){state=new CameraState();cameras.Add(camera,state);}
            if(state.Frame==Time.frameCount&&state.Projection==view.ViewProjection&&state.Position==view.CameraPosition){
                for(int i=0;i<state.Alive;i++){output.Add(state.Items[i]);}return;
            }
            if(!source.TryBeginFrame(in view,this.transform,out VirtualGeometryGeometryView frame)){return;}
            long started=Stopwatch.GetTimestamp();
            using(CutSelectMarker.Auto()){state.Cut.Select(source,in frame,pool,targetPixels,0.1f,this.maximumSelected);}
            if(pool.Connected!=null&&source is IVirtualGeometryConnectedMeshSource connected){CollectConnected(camera,state,in frame,connected,output,started);return;}
            int used=0,deepest=-1;
            foreach(int id in state.Cut.Selected){
                if(!pool.IsReady(id)){continue;}
                if(used==state.Items.Count){state.Items.Add(new Drawable(this));}
                Drawable drawable=state.Items[used];
                if(!source.TryPlace(id,in frame,drawable.Properties,out VirtualGeometryInstancePose pose)){continue;}
                var placed=new VirtualGeometryDrawPlacement{ObjectToWorld=pose.ObjectToWorld,ObjectToCull=pose.ObjectToCull,
                    CameraPosition=pose.CullSpace.CameraPosition,ViewProjection=pose.CullSpace.ViewProjection,Planes=pose.CullSpace.Planes,
                    NearPlane=pose.CullSpace.NearPlane,MaximumScale=frame.Scale,OcclusionAllowed=pose.CullSpace.OcclusionAllowed,
                    Properties=drawable.Properties,VertexBase=pool.Slot(id)*source.Topology.Vertices.Length,BoundsBase=pool.Slot(id)};
                drawable.Placement=placed;drawable.Active=true;output.Add(drawable);used++;
                deepest=Math.Max(deepest,source.Describe(id).DetailLevel);
            }
            for(int i=used;i<state.Alive;i++){state.Items[i].Active=false;}
            state.Alive=used;state.Frame=Time.frameCount;state.Projection=view.ViewProjection;state.Position=view.CameraPosition;
            pool.Page.RequireVisibleIndexBudget(this,checked(used*pool.Page.VisibleIndexCapacity),128*1024*1024/4);
            LastSelectMilliseconds=(float)((Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency);
            DeepestSelectedLevel=deepest;SelectedCount=state.Cut.Selected.Count;DrawnCount=used;LastProjectionScale=view.ProjectionScale;DrawError=null;
        }
    }
}
