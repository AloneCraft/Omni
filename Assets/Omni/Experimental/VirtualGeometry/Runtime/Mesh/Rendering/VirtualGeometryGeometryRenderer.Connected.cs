using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Unity.Profiling;
using L=Omni.Logical;

namespace VirtualizedGeometry{
    public sealed partial class VirtualGeometryGeometryRenderer{
        private static readonly ProfilerMarker PublicationMarker=new ProfilerMarker("VG.Provider.Publication");
        private static readonly ProfilerMarker PlacementMarker=new ProfilerMarker("VG.Provider.Placement");
        private static readonly ProfilerMarker CanonicalPrepareMarker=new ProfilerMarker("VG.Provider.CanonicalPrepare");
        private sealed partial class CameraState{
            internal VirtualGeometryConnectedPool.Lease Publication,PendingPublication;
            internal VirtualGeometryConnectedPool.Frame SharedFrame,PendingFrame;
            internal object SharedState,PendingSharedState;
            internal readonly List<int> PublishedVisible=new List<int>();
            internal readonly Dictionary<int,(Vector3 high,Vector3 low)> Offsets=new Dictionary<int,(Vector3,Vector3)>();
        }
        public long AllocatedGeometryBytes=>pool?.GeometryAllocationBytes??0;
        public long RetainedCpuGeometryBytes=>pool?.RetainedCpuGeometryBytes??0;
        public int SharedBoundaryVertexCount=>pool?.Connected?.ResidentBoundaryVertices??0;
        public int ResidentIndexPatterns=>pool?.PatternCount??0;
        public long AllocatedCanonicalPositionBytes=>pool?.Connected?.AllocatedCanonicalBytes??0;
        public long AllocatedTemplateIndexBytes=>pool?.Connected?.AllocatedTemplateIndexBytes??0;
        public double TemplateCreationCpuMilliseconds=>pool?.Connected?.TemplateCreationCpuMilliseconds??0;
        public float LastPublicationMilliseconds{get;private set;}
        public int CompleteGroupCount{get;private set;}
        public int PublishedGroupCount{get;private set;}
        private void TouchPublications(){
            var dead=new List<Camera>();
            foreach(var pair in cameras){
                if(pair.Key==null){Retire(pair.Value);dead.Add(pair.Key);continue;}
                if(pair.Value.Publication!=null){foreach(int group in pair.Value.Publication.Cut.Groups){pool.Touch(group,float.MaxValue);}}
                if(pair.Value.PendingPublication!=null){foreach(int group in pair.Value.PendingPublication.Cut.Groups){pool.Touch(group,float.MaxValue);}}
            }
            foreach(var camera in dead){cameras.Remove(camera);}
        }
        private static void Retire(CameraState state){
            state.PendingPublication?.Dispose();state.Publication?.Dispose();
            if(state.PendingFrame!=null&&!ReferenceEquals(state.PendingFrame,state.SharedFrame)){state.PendingFrame.Dispose();}state.SharedFrame?.Dispose();
            state.PendingPublication=null;state.Publication=null;state.SharedFrame=null;state.PendingFrame=null;
        }
        private void DisposePublications(){foreach(var state in cameras.Values){Retire(state);}}

        private void CollectConnected(Camera camera,CameraState state,in VirtualGeometryGeometryView frame,IVirtualGeometryConnectedMeshSource connected,List<IVirtualGeometryDrawable> output,long started){
            if(camera.cameraType==CameraType.Game){CompleteGroupCount=state.Cut.Complete.Count;PublishedGroupCount=state.Publication?.Cut.Groups.Length??0;}
            var requested=state.Publication==null?source.Roots:state.Cut.Complete;
            using(PublicationMarker.Auto()){
            if(connected.TryPrepareCut(requested,pool,pool.CpuVertices,state.PendingPublication?.Cut??state.Publication?.Cut,out var plan)&&
                connected.TrySharedFrame(in frame,state.PendingSharedState??state.SharedState,out var sharedState,out var origin)){
                bool unchanged=state.Publication!=null&&state.Publication.Cut.SamePublication(plan)&&VirtualGeometrySharedVertexPool.Same(in state.SharedFrame.Origin,in origin);
                if(unchanged&&state.PendingPublication!=null){state.PendingPublication.Dispose();if(state.PendingFrame!=null&&!ReferenceEquals(state.PendingFrame,state.SharedFrame)){state.PendingFrame.Dispose();}state.PendingPublication=null;state.PendingFrame=null;state.PendingSharedState=null;}
                if(!unchanged){
                    bool samePending=state.PendingPublication!=null&&state.PendingPublication.Cut.SamePublication(plan)&&VirtualGeometrySharedVertexPool.Same(in state.PendingFrame.Origin,in origin);
                    if(!samePending){
                        state.PendingPublication?.Dispose();if(state.PendingFrame!=null&&!ReferenceEquals(state.PendingFrame,state.SharedFrame)){state.PendingFrame.Dispose();}
                        state.PendingPublication=pool.Connected.Acquire(plan);state.PendingFrame=null;state.PendingSharedState=sharedState;
                        if(state.PendingPublication!=null){state.PendingFrame=pool.Connected.PrepareFrame(in origin,state.SharedFrame);}
                        if(state.PendingPublication!=null&&state.PendingFrame==null){state.PendingPublication.Dispose();state.PendingPublication=null;state.PendingSharedState=null;}
                    }
                    if(state.PendingPublication!=null){
                        bool prepared;using(CanonicalPrepareMarker.Auto()){prepared=state.PendingFrame.Prepare(state.PendingPublication,pool.CanonicalBudget);}pool.ConsumeCanonicalBudget(state.PendingFrame.LastUploadBytes);
                        if(prepared){
                            pool.Connected.Apply(state.PendingPublication,pool.Slot,pool.CpuVertices);
                            state.Publication?.Dispose();if(state.SharedFrame!=null&&!ReferenceEquals(state.SharedFrame,state.PendingFrame)){state.SharedFrame.Dispose();}
                            state.Publication=state.PendingPublication;state.SharedFrame=state.PendingFrame;state.SharedState=state.PendingSharedState;
                            state.PendingPublication=null;state.PendingFrame=null;state.PendingSharedState=null;
                        }
                    }
                }
            }
            }
            state.PublishedVisible.Clear();state.Offsets.Clear();int used=0,deepest=-1;var counts=new Dictionary<VirtualGeometryGpuPage,int>();
            // 公開が無い・欠けた group がある・置けなかった group があるフレームの結果は、使い回さない(次のフレームでやり直す)。
            state.Incomplete=state.Publication==null;
            using(PlacementMarker.Auto()){
            if(state.Publication!=null){foreach(var region in state.Publication.Cut.Regions){
                int group=region.Group;var description=source.Describe(group);
                var groupOrigin=description.Origin;var sharedOrigin=state.SharedFrame.Origin;
                if(L.Vector3.TrySubtract(in groupOrigin,in sharedOrigin,out var difference)&&difference.X.TryToDouble(out double dx)&&difference.Y.TryToDouble(out double dy)&&difference.Z.TryToDouble(out double dz)){
                    var high=new Vector3((float)dx,(float)dy,(float)dz);var low=new Vector3((float)(dx-high.x),(float)(dy-high.y),(float)(dz-high.z));state.Offsets[group]=(high,low);
                }
                if(!frame.IsVisible(in description)||!source.IsVisible(group,in frame)){continue;}
                if(!pool.IsReady(group)){DrawError="A published page lost residency.";state.Incomplete=true;continue;}
                if(used==state.Items.Count){state.Items.Add(new Drawable(this));}var drawable=state.Items[used];
                if(!source.TryPlace(group,in frame,drawable.Properties,out var pose)||!connected.TrySharedPlacement(group,in frame,state.SharedState,drawable.Properties,out var world)){state.Incomplete=true;continue;}
                var page=pool.Connected.Page(region.Pattern,region.Topology);drawable.DrawPage=page;
                drawable.Placement=new VirtualGeometryDrawPlacement{ObjectToWorld=world,ObjectToCull=pose.ObjectToCull,CameraPosition=pose.CullSpace.CameraPosition,
                    ViewProjection=pose.CullSpace.ViewProjection,Planes=pose.CullSpace.Planes,NearPlane=pose.CullSpace.NearPlane,MaximumScale=frame.Scale,
                    BoundsPadding=region.BoundsPadding,Properties=drawable.Properties,VertexBase=pool.Slot(group)*source.Topology.Vertices.Length,BoundsBase=pool.Slot(group),CanonicalPositions=state.SharedFrame.Positions};
                drawable.Active=true;output.Add(drawable);used++;state.PublishedVisible.Add(group);deepest=Math.Max(deepest,description.DetailLevel);
                state.Offsets[group]=(drawable.Properties.GetVector("_VGSharedFrameOffsetHigh"),drawable.Properties.GetVector("_VGSharedFrameOffsetLow"));
                counts.TryGetValue(page,out int count);counts[page]=count+1;
            }}
            }
            for(int i=used;i<state.Alive;i++){state.Items[i].Active=false;}state.Alive=used;state.Frame=Time.frameCount;
            foreach(var pair in counts){pair.Key.RequireVisibleIndexBudget(this,checked(pair.Value*pair.Key.VisibleIndexCapacity),128*1024*1024/4);}
            LastPublicationMilliseconds=(float)((Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency);
            if(camera.cameraType==CameraType.Game){DeepestSelectedLevel=deepest;SelectedCount=state.PublishedVisible.Count;DrawnCount=used;LastProjectionScale=frame.Projection;LastSelectMilliseconds=LastPublicationMilliseconds;}
        }
        /// <summary>指定Cameraの実際の公開世代と、GPUと同じfloat位置から三角形を取得する。</summary>
        public bool TryGetPublishedTriangle(Camera camera,int group,int triangle,out VirtualGeometrySharedLocalTriangle value){
            value=default;
            if(camera==null||pool?.Connected==null||!cameras.TryGetValue(camera,out var state)||state.Publication==null||!state.Offsets.TryGetValue(group,out var offset)){return false;}
            return pool.Connected.Triangle(state.Publication,state.SharedFrame,group,triangle,pool.CpuVertices(group),offset.high,offset.low,out value);
        }
        public bool TryGetPublishedRegion(Camera camera,int group,out VirtualGeometryConnectedRegion region){
            region=null;if(camera==null||!cameras.TryGetValue(camera,out var state)||state.Publication==null||!state.Publication.Regions.TryGetValue(group,out var binding)){return false;}region=binding.Region;return true;
        }
    }
}
