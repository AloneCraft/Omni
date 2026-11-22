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
        // 公開の中の内訳(2026-11-21、降りる区間で公開の自分の時間が約 14 ms あり、どこが重いかを分けるため)
        private static readonly ProfilerMarker PrepareCutMarker=new ProfilerMarker("VG.Publication.PrepareCut");
        private static readonly ProfilerMarker SharedFrameMarker=new ProfilerMarker("VG.Publication.SharedFrame");
        private static readonly ProfilerMarker AcquireMarker=new ProfilerMarker("VG.Publication.Acquire");
        private static readonly ProfilerMarker PrepareFrameMarker=new ProfilerMarker("VG.Publication.PrepareFrame");
        private static readonly ProfilerMarker ApplyMarker=new ProfilerMarker("VG.Publication.Apply");
        // 配置の中の内訳(2026-11-22、配置が 1 フレーム約 11 ms で、どこが重いかを分けるため)
        private static readonly ProfilerMarker OffsetsMarker=new ProfilerMarker("VG.Placement.Offsets");
        private static readonly ProfilerMarker VisibleMarker=new ProfilerMarker("VG.Placement.Visible");
        private static readonly ProfilerMarker PlaceMarker=new ProfilerMarker("VG.Placement.Place");
        private static readonly ProfilerMarker SharedPlaceMarker=new ProfilerMarker("VG.Placement.SharedPlace");
        private static readonly ProfilerMarker DrawableMarker=new ProfilerMarker("VG.Placement.Drawable");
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
            bool cutPrepared;VirtualGeometryConnectedCut plan;
            using(PrepareCutMarker.Auto()){cutPrepared=connected.TryPrepareCut(requested,pool,pool.CpuVertices,state.PendingPublication?.Cut??state.Publication?.Cut,out plan);}
            bool framePrepared=false;object sharedState=null;L.Vector3 origin=default;
            if(cutPrepared){using(SharedFrameMarker.Auto()){framePrepared=connected.TrySharedFrame(in frame,state.PendingSharedState??state.SharedState,out sharedState,out origin);}}
            if(cutPrepared&&framePrepared){
                bool unchanged=state.Publication!=null&&state.Publication.Cut.SamePublication(plan)&&VirtualGeometrySharedVertexPool.Same(in state.SharedFrame.Origin,in origin);
                if(unchanged&&state.PendingPublication!=null){state.PendingPublication.Dispose();if(state.PendingFrame!=null&&!ReferenceEquals(state.PendingFrame,state.SharedFrame)){state.PendingFrame.Dispose();}state.PendingPublication=null;state.PendingFrame=null;state.PendingSharedState=null;}
                if(!unchanged){
                    bool samePending=state.PendingPublication!=null&&state.PendingPublication.Cut.SamePublication(plan)&&VirtualGeometrySharedVertexPool.Same(in state.PendingFrame.Origin,in origin);
                    if(!samePending){
                        // 待っている公開を置き換えるときは、新しい公開を先に登録してから古い方を手放す。
                        // 先に手放すと、両方に共通する region(ほとんど全部)の登録が一度外れ、毎回登録し直しになった
                        // (降りる区間で 1 回あたり約 190 region・5 万接続。2026-11-22 の測定)。
                        var oldPublication=state.PendingPublication;var oldFrame=state.PendingFrame;
                        VirtualGeometryConnectedPool.Lease next;using(AcquireMarker.Auto()){next=pool.Connected.Acquire(plan);}
                        // 置き場が足りないときは、古い方を手放してから、これまでどおりもう一度試す
                        if(next==null&&oldPublication!=null){oldPublication.Dispose();oldPublication=null;using(AcquireMarker.Auto()){next=pool.Connected.Acquire(plan);}}
                        VirtualGeometryConnectedPool.Frame nextFrame=null;
                        if(next!=null){
                            // 原点が同じなら、待っていた位置の入れ物をそのまま使う(新しく作ると全頂点を送り直す)
                            bool reuse=oldFrame!=null&&!ReferenceEquals(oldFrame,state.SharedFrame)&&VirtualGeometrySharedVertexPool.Same(in oldFrame.Origin,in origin);
                            if(reuse){nextFrame=oldFrame;}else{using(PrepareFrameMarker.Auto()){nextFrame=pool.Connected.PrepareFrame(in origin,state.SharedFrame);}}
                            if(nextFrame==null){next.Dispose();next=null;}
                        }
                        oldPublication?.Dispose();
                        if(oldFrame!=null&&!ReferenceEquals(oldFrame,state.SharedFrame)&&!ReferenceEquals(oldFrame,nextFrame)){oldFrame.Dispose();}
                        state.PendingPublication=next;state.PendingFrame=nextFrame;state.PendingSharedState=next!=null?sharedState:null;
                    }
                    if(state.PendingPublication!=null){
                        bool prepared;using(CanonicalPrepareMarker.Auto()){prepared=state.PendingFrame.Prepare(state.PendingPublication,pool.CanonicalBudget);}pool.ConsumeCanonicalBudget(state.PendingFrame.LastUploadBytes);
                        if(prepared){
                            using(ApplyMarker.Auto()){pool.Connected.Apply(state.PendingPublication,pool.Slot,pool.CpuVertices);}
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
                OffsetsMarker.Begin();
                var groupOrigin=description.Origin;var sharedOrigin=state.SharedFrame.Origin;
                if(L.Vector3.TrySubtract(in groupOrigin,in sharedOrigin,out var difference)&&difference.X.TryToDouble(out double dx)&&difference.Y.TryToDouble(out double dy)&&difference.Z.TryToDouble(out double dz)){
                    var high=new Vector3((float)dx,(float)dy,(float)dz);var low=new Vector3((float)(dx-high.x),(float)(dy-high.y),(float)(dz-high.z));state.Offsets[group]=(high,low);
                }
                OffsetsMarker.End();
                bool visible;using(VisibleMarker.Auto()){visible=frame.IsVisible(in description)&&source.IsVisible(group,in frame);}
                if(!visible){continue;}
                if(!pool.IsReady(group)){DrawError="A published page lost residency.";state.Incomplete=true;continue;}
                if(used==state.Items.Count){state.Items.Add(new Drawable(this));}var drawable=state.Items[used];
                bool placed;VirtualGeometryInstancePose pose;using(PlaceMarker.Auto()){placed=source.TryPlace(group,in frame,drawable.Properties,out pose);}
                Matrix4x4 world=default;if(placed){using(SharedPlaceMarker.Auto()){placed=connected.TrySharedPlacement(group,in frame,state.SharedState,drawable.Properties,out world);}}
                if(!placed){state.Incomplete=true;continue;}
                DrawableMarker.Begin();
                var page=pool.Connected.Page(region.Pattern,region.Topology);drawable.DrawPage=page;
                drawable.Placement=new VirtualGeometryDrawPlacement{ObjectToWorld=world,ObjectToCull=pose.ObjectToCull,CameraPosition=pose.CullSpace.CameraPosition,
                    ViewProjection=pose.CullSpace.ViewProjection,Planes=pose.CullSpace.Planes,NearPlane=pose.CullSpace.NearPlane,MaximumScale=frame.Scale,
                    BoundsPadding=region.BoundsPadding,Properties=drawable.Properties,VertexBase=pool.Slot(group)*source.Topology.Vertices.Length,BoundsBase=pool.Slot(group),CanonicalPositions=state.SharedFrame.Positions};
                drawable.Active=true;output.Add(drawable);used++;state.PublishedVisible.Add(group);deepest=Math.Max(deepest,description.DetailLevel);
                state.Offsets[group]=(drawable.Properties.GetVector("_VGSharedFrameOffsetHigh"),drawable.Properties.GetVector("_VGSharedFrameOffsetLow"));
                counts.TryGetValue(page,out int count);counts[page]=count+1;
                DrawableMarker.End();
            }}
            }
            for(int i=used;i<state.Alive;i++){state.Items[i].Active=false;}state.Alive=used;state.Frame=VirtualGeometryFrameClock.Current;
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
