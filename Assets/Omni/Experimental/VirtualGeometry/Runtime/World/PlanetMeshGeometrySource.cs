using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World{
    /// <summary>惑星固有の格子・標高を、汎用VGの局所mesh/page producerへ変換する。選択・退避・描画は所有しない。</summary>
    public sealed partial class PlanetMeshGeometrySource:IVirtualGeometryGeometrySource,IVirtualGeometryGeometryBoundsSink,IVirtualGeometryProtectedGroups{
        private sealed class Group{
            public int Id,Parent;public PlanetCellKey Key;public PlanetCellFrame Frame;
            public int[] Inputs;public bool Prepared,HasGrid,FramePrepared;public int PreparedFrame=-1;
            public Vector4 Bounds;public bool BoundsValid;
            public readonly Dictionary<int,VirtualGeometrySharedVertex> CanonicalBoundary=new Dictionary<int,VirtualGeometrySharedVertex>();
        }
        private readonly Dictionary<PlanetCellKey,int> ids=new Dictionary<PlanetCellKey,int>();
        private readonly List<Group> groups=new List<Group>();
        private readonly int[] roots={0,1,2,3,4,5};
        private readonly IPlanetHeightProvider heights;
        private readonly IPlanetCellHeightSource grids;
        private readonly IPlanetCellPropertySource properties;
        private readonly IPlanetPlacement placement;
        private readonly float radius;
        private readonly int maximumLevel;
        private readonly L.Scalar logicalRadius;
        private readonly CancellationTokenSource shutdown=new CancellationTokenSource();
        private readonly double[] ringScratch=new double[67*67],shadeScratch=new double[67*67];
        private readonly Func<PlanetCellKey,float> errorMetric;
        private int epoch=1;
        [ThreadStatic] private static PlanetCellMeshBuilder workerBuilder;
        private bool disposed;
        public bool UsePreparedSampling{get;set;}=true;
        private readonly HashSet<int> forcedRefinement=new HashSet<int>();
        private readonly List<int> protectedGroups=new List<int>();
        public IReadOnlyList<int> ProtectedGroups=>protectedGroups;
        public bool MustRefine(int id)=>forcedRefinement.Contains(id);
        public int Epoch=>epoch;
        public int CatalogCapacity=>65536;
        public IReadOnlyList<int> Roots=>roots;
        public VirtualGeometryPage Topology{get;}
        public int MaximumLevel=>maximumLevel;
        public IPlanetHeightProvider Heights=>heights;
        public PlanetMeshGeometrySource(IPlanetHeightProvider heights,IPlanetCellHeightSource grids,IPlanetCellPropertySource properties,
            IPlanetPlacement placement,float radius,int maximumLevel,Func<PlanetCellKey,float> sourceError){
            this.heights=heights??throw new ArgumentNullException(nameof(heights));this.grids=grids;this.properties=properties;
            this.placement=placement??throw new ArgumentNullException(nameof(placement));this.radius=radius;this.maximumLevel=maximumLevel;
            this.errorMetric=sourceError??throw new ArgumentNullException(nameof(sourceError));
            if(!L.Scalar.TryFromFloat(radius,out logicalRadius)){throw new ArgumentOutOfRangeException(nameof(radius));}
            Topology=TopologyFor(0);
            for(int face=0;face<6;face++){Add(PlanetCellKey.Root(face),-1);}
        }
        private int Add(PlanetCellKey key,int parent){
            if(groups.Count>=CatalogCapacity){throw new InvalidOperationException("Procedural geometry catalog capacity exhausted.");}
            if(!PlanetCellFrame.TryCreate(in key,in logicalRadius,out PlanetCellFrame frame)){throw new InvalidOperationException("Planet local frame is unavailable.");}
            int id=groups.Count;groups.Add(new Group{Id=id,Parent=parent,Key=key,Frame=frame});ids.Add(key,id);return id;
        }
        public int IdFor(in PlanetCellKey key){
            if(ids.TryGetValue(key,out int id)){return id;}
            PlanetCellKey parent=key.Parent();int parentId=IdFor(in parent);Inputs(parentId);return ids[key];
        }
        public PlanetCellKey KeyFor(int id)=>groups[id].Key;
        public VirtualGeometryGeometryGroup Describe(int id){
            Group g=groups[id];Vector3 center;float extent;
            if(g.BoundsValid){center=new Vector3(g.Bounds.x,g.Bounds.y,g.Bounds.z);extent=g.Bounds.w;}
            else{
                float angle=Mathf.PI*0.5f*Mathf.Pow(2,-g.Key.Level);
                center=-g.Frame.ApproximateOrigin.normalized*g.Frame.HeightShift;
                extent=(float)Math.Min(2*radius,radius*angle*1.5)+((float)heights.MaximumAbsoluteHeightMeters)+Quad(g.Key.Level)*2;
            }
            return new VirtualGeometryGeometryGroup(id,g.Parent,g.Key.Level,g.Frame.Origin,center,extent,errorMetric(g.Key),g.Key.Level<maximumLevel);
        }
        public IReadOnlyList<int> Inputs(int id){
            Group g=groups[id];if(g.Key.Level>=maximumLevel){return Array.Empty<int>();}
            if(g.Inputs==null){g.Inputs=new int[4];for(int i=0;i<4;i++){g.Inputs[i]=Add(g.Key.Child(i),id);}}
            return g.Inputs;
        }
        public bool Prepare(int id,float priority){
            if(disposed){return false;}Group g=groups[id];if(g.Prepared&&g.PreparedFrame==Time.frameCount){return true;}
            bool shading=false;PlanetCellHeightStatus status=PlanetCellHeightStatus.NotProvided;
            if(grids!=null){
                status=grids is IPlanetGridHeightSource variable?variable.TryGetRingHeights(in g.Frame,64,priority,ringScratch,shadeScratch,out shading):
                    grids.TryGetRingHeights(in g.Key,priority,ringScratch,shadeScratch,out shading);
                if(status==PlanetCellHeightStatus.Pending||status==PlanetCellHeightStatus.Unavailable){return false;}
            }
            if(!g.FramePrepared){
                double h=PlanetCellMeshBuilder.CenterHeight(in g.Frame,heights,Quad(g.Key.Level));
                if(double.IsFinite(h)&&g.Frame.TryWithHeightShift((float)h,out PlanetCellFrame lifted)){g.Frame=lifted;}
                else if(status==PlanetCellHeightStatus.NotProvided){return false;}
                g.FramePrepared=true;
            }
            // geometryだけをReadyにすると、選択器が境界入力のない細部へ進み、全cutの公開を待たせる。
            if(!PrepareBoundary(g,priority)){return false;}
            g.HasGrid=status==PlanetCellHeightStatus.Ready;
            g.Prepared=true;g.PreparedFrame=Time.frameCount;return true;
        }
        public Task<VirtualGeometryPagePayload> ReadAsync(int page,CancellationToken cancellation){
            Group group=groups[page];
            if(!group.Prepared){throw new InvalidOperationException("Geometry was requested before its input became ready.");}
            PlanetCellFrame frame=group.Frame;double[] grid=null,shading=null;
            if(group.HasGrid){
                bool hasShading;
                PlanetCellHeightStatus status=grids is IPlanetGridHeightSource variable?variable.TryGetRingHeights(in frame,64,float.MaxValue,ringScratch,shadeScratch,out hasShading):
                    grids.TryGetRingHeights(in frame.Key,float.MaxValue,ringScratch,shadeScratch,out hasShading);
                if(status!=PlanetCellHeightStatus.Ready){throw new InvalidOperationException("A prepared height grid was lost before generation.");}
                grid=(double[])ringScratch.Clone();if(hasShading){shading=(double[])shadeScratch.Clone();}
            }
            group.Prepared=false;
            CancellationTokenSource linked=CancellationTokenSource.CreateLinkedTokenSource(cancellation,shutdown.Token);
            bool preparedSampling=this.UsePreparedSampling;
            if(grid!=null&&this.CpuBuildBackend!=PlanetCpuBuildBackend.Legacy&&PlanetCellNativeBuild.PlatformSupported)return this.ReadNative(in frame,grid,shading,linked);
            bool threadSafe=heights is IThreadSafePlanetHeightProvider&&(!(heights is PlanetAmplifiedHeightProvider amplified)||amplified.IsThreadSafe);
            if(grid==null&&preparedSampling&&this.CpuBuildBackend!=PlanetCpuBuildBackend.Legacy&&PlanetCellNativeBuild.PlatformSupported&&threadSafe&&PlanetPreparedHeightSampler.TryCreate(heights,Quad(frame.Key.Level))?.SupportsNative==true)return this.ReadNativeProvider(frame,linked);
            VirtualGeometryPagePayload Build(){
                try{
                    linked.Token.ThrowIfCancellationRequested();
                    var builder=workerBuilder??(workerBuilder=new PlanetCellMeshBuilder(64));var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                    builder.UsePreparedSampling=preparedSampling;
                    float quad=Quad(frame.Key.Level);PlanetCellSelector.FaceRange(in frame.Key,out float s,out float t,out float size);
                    bool ok=grid!=null?builder.BuildFromHeights(in frame,radius,grid,shading??Array.Empty<double>(),quad*2,new Vector4(s,t,size,0),vertices,0,out _,out _,out _):
                        builder.Build(in frame,radius,heights,quad,quad*2,new Vector4(s,t,size,0),vertices,0,out _,out _,out _,linked.Token);
                    linked.Token.ThrowIfCancellationRequested();
                    if(!ok){throw new InvalidOperationException("The geometry input became unavailable during generation.");}
                    return new VirtualGeometryPagePayload(vertices,Array.Empty<uint>());
                }finally{linked.Dispose();}
            }
            if(Application.platform==RuntimePlatform.WebGLPlayer||(grid==null&&!threadSafe)){return Task.FromResult(Build());}
            return Task.Run(Build);
        }
        private float Quad(int level)=>radius*(Mathf.PI*0.5f)*Mathf.Pow(2,-level)/64;
        public void SetPublishedBounds(int id,Vector4 bounds){groups[id].Bounds=bounds;groups[id].BoundsValid=true;}
        public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out VirtualGeometryGeometryView frame){
            frame=default;if(!placement.TryBeginFrame(in view,transform,out PlanetPlacementFrame planet)){return false;}
            frame=new VirtualGeometryGeometryView(planet.CameraLocal,planet.LocalToCull,planet.CullSpace,planet.LocalToCullScale,view.ProjectionScale,planet.CullSpace.NearPlane,view.Orthographic,planet);
            return true;
        }
        public bool TryPlace(int id,in VirtualGeometryGeometryView frame,MaterialPropertyBlock block,out VirtualGeometryInstancePose pose){
            pose=default;Group g=groups[id];
            var planet=(PlanetPlacementFrame)frame.PlacementState;
            if(!placement.Describe(in planet,in g.Frame,out Matrix4x4 world,out Matrix4x4 cull,block)){return false;}
            Vector3 up=g.Frame.ApproximateOrigin.normalized;
            block.SetVector("_PlanetCellUp",new Vector4(up.x,up.y,up.z,radius+g.Frame.HeightShift));
            block.SetVector("_PlanetCellQuad",new Vector4(Quad(g.Key.Level),0,0,0));block.SetVector("_PlanetCellRef",Vector4.zero);
            var group=Describe(id);float priority=frame.ScreenError(in group);
            if(!float.IsFinite(priority)||priority<0){priority=0;}
            properties?.WriteProperties(in g.Key,priority,block);
            pose=new VirtualGeometryInstancePose(world,cull,planet.CullSpace);return true;
        }
        public bool IsVisible(int id,in VirtualGeometryGeometryView view){
            var planet=(PlanetPlacementFrame)view.PlacementState;
            if(view.Orthographic||planet.Display!=null){return true;}
            if(!view.Eye.X.TryToDouble(out double x)||!view.Eye.Y.TryToDouble(out double y)||!view.Eye.Z.TryToDouble(out double z)){return true;}
            double amplitude=heights.MaximumAbsoluteHeightMeters,altitude=Math.Sqrt(x*x+y*y+z*z)-radius;
            double above=altitude+amplitude,inner=radius-amplitude,outer=radius+amplitude;
            if(!(above>0)){return true;}
            var group=Describe(id);
            if(!L.Vector3.TrySubtract(group.Origin,view.Eye,out L.Vector3 delta)||!delta.TryToFloat3(out Unity.Mathematics.float3 value)){return true;}
            double distance=((Vector3)value+group.BoundsCenter).magnitude-group.BoundsRadius;
            return distance<=Math.Sqrt(above*(above+2*inner))+Math.Sqrt((outer-inner)*(outer+inner));
        }
        public PlanetCellFrame Frame(in PlanetCellKey key){int id=IdFor(in key);Prepare(id,float.MaxValue*.5f);return groups[id].Frame;}
        public float QuadArc(int level)=>Quad(level);
        public void SetContactRegions(IReadOnlyList<PlanetContactRegion> regions){
            forcedRefinement.Clear();var protectedSet=new HashSet<int>();
            if(regions!=null){foreach(var region in regions){
                foreach(PlanetCellKey key in PlanetCellLocator.KeysAround(region.Point,region.Radius,region.Level,radius)){
                    int id=IdFor(in key);protectedSet.Add(id);
                    while(groups[id].Parent>=0){
                        int parent=groups[id].Parent;forcedRefinement.Add(parent);
                        foreach(int child in Inputs(parent)){protectedSet.Add(child);}
                        id=parent;
                    }
                }
            }}
            protectedGroups.Clear();protectedGroups.AddRange(protectedSet);protectedGroups.Sort();
        }
        public bool TrySampleMeshHeight(in L.Vector3 point,int level,out double height){
            height=0;if(!point.X.TryToDouble(out double x)||!point.Y.TryToDouble(out double y)||!point.Z.TryToDouble(out double z)){return false;}
            PlanetCellKey key=PlanetCellLocator.KeyAt(x,y,z,level);int id=IdFor(in key);
            if(!Prepare(id,float.MaxValue*0.5f)){return false;}Group g=groups[id];
            return PlanetMeshSurfaceSampler.TrySample(in g.Frame,radius,64,heights,g.HasGrid?ringScratch:Array.Empty<double>(),in point,out height,Quad(level));
        }
        public void Dispose(){if(disposed){return;}disposed=true;shutdown.Cancel();Interlocked.Increment(ref epoch);this.PumpNativeReads();}
    }
}
