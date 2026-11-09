using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using VirtualizedGeometry;

namespace VirtualGeometry.World{
    /// <summary>1 Layerの永続GPU表。全viewを同じtrackerへ接続し、最後のqueue完了まで旧poolも保持する。</summary>
    internal sealed class PlanetGpuTerrainPool:IDisposable{
        internal readonly struct View{
            internal readonly PlanetGpuTerrainPool Owner;internal readonly uint Frame;internal readonly RenderGraph Graph;
            internal readonly VirtualGeometrySlotLifetimeBuffers Lifetime;
            internal readonly PlanetGpuRecordBuffer Geometry,Vertices,Bounds,Words,Storage;
            internal View(PlanetGpuTerrainPool owner,RenderGraph graph,uint frame){
                Owner=owner;Frame=frame;Graph=graph;Lifetime=owner.ImportLifetime(graph);Geometry=PlanetGpuRecordBuffer.Import(graph,owner.Geometry);
                Vertices=PlanetGpuRecordBuffer.Import(graph,owner.Vertices);Bounds=PlanetGpuRecordBuffer.Import(graph,owner.Bounds);
                Words=owner.Words!=null?PlanetGpuRecordBuffer.Import(graph,owner.Words):default;Storage=owner.Storage!=null?PlanetGpuRecordBuffer.Import(graph,owner.Storage):default;
            }
        }
        private sealed class Feedback{internal BufferHandle Handle;internal Operation Operation;}
        private sealed class Operation{
            internal PlanetGpuTerrainPool Owner;internal ulong Serial;internal Action<AsyncGPUReadbackRequest> Result;internal Action Release;internal bool Finished;
            internal void Complete(AsyncGPUReadbackRequest request){if(Finished){return;}Finished=true;try{Result(request);}finally{Finish();}}
            internal void Abandon(){if(Finished){return;}Finished=true;Finish();}
            private void Finish(){try{Release?.Invoke();}finally{Owner.operations.Remove(this);Owner.PendingOperations--;Owner.TryFinalize();}}
        }
        private readonly struct HeldView{
            internal readonly ulong Serial;internal readonly IDisposable Retention;
            internal HeldView(ulong serial,IDisposable retention){Serial=serial;Retention=retention;}
        }
        private readonly List<Operation> operations=new List<Operation>();
        private readonly List<HeldView> heldViews=new List<HeldView>();
        private int pendingFences;private bool recoveryFence,finalizing;
        internal const int MaximumPendingContexts=2;
        internal int PendingContextFences=>pendingFences;
        internal bool MetadataPending=>patchPending;
        internal int HeldViewCount=>heldViews.Count;
        internal readonly PlanetLayerSource Source;internal readonly PlanetLayerSource.GpuRetirementTracker Tracker;
        internal readonly GraphicsBuffer Identity,Ready,Use,Safety,Geometry,Vertices,Bounds,Words,Storage;
        private readonly ComputeShader lifetimeShader,geometryShader;private readonly int consumer,capacity;
        private bool initialized,patchPending,retirementRequested,queryPending;
        private int offerLimit=128,scanLimit=512;private ulong work,queuedFence,completedFence;
        private int metadataCallbacks,queryCallbacks,fenceCallbacks;
        internal string PendingDescription=>$"ops={PendingOperations}, patch={patchPending}, query={queryPending}, batch={Tracker.Pending?.Stage}, work={work}, queued={queuedFence}, completed={completedFence}, callbacks={metadataCallbacks}/{queryCallbacks}/{fenceCallbacks}, error={Error}";
        internal bool IsRetiring{get;private set;}internal bool IsDisposed{get;private set;}
        internal int PendingOperations{get;private set;}internal int LastReleasedCount{get;private set;}
        internal uint LastCompletedBatchSerial{get;private set;}
        internal string Error{get;private set;}internal string LastRetirementReason{get;private set;}
        internal int Capacity=>capacity;
        internal uint Epoch=>Tracker.Epoch;
        private PlanetGpuTerrainPool(PlanetLayerSource source,PlanetLayerSource.GpuRetirementTracker tracker,int consumer,ComputeShader lifetime,ComputeShader geometry){
            Source=source;Tracker=tracker;this.consumer=consumer;lifetimeShader=lifetime;geometryShader=geometry;
            Vertices=source.PoolVertices;Bounds=source.ClusterBounds;Words=source.TerrainStorageWords;Storage=source.TerrainStorageRecords;
            capacity=source.PoolCapacity;var allocated=new List<GraphicsBuffer>();
            GraphicsBuffer Buffer(int count,int stride){var b=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,stride);allocated.Add(b);return b;}
            try{Identity=Buffer(capacity,8);Identity.SetData(new uint2[capacity]);Ready=Buffer(capacity,4);Use=Buffer(capacity,16);Safety=Buffer(4,4);Geometry=Buffer(capacity,64);}
            catch{foreach(var b in allocated){b.Dispose();}throw;}
        }
        internal static bool TryCreate(PlanetLayerSource source,out PlanetGpuTerrainPool pool,out string reason){
            pool=null;reason=null;if(source==null||!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){reason="GPU terrain pool unavailable";return false;}
            var lifetime=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometrySlotLifetime");var geometry=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainGeometryPatch");
            if(lifetime==null||geometry==null){reason="GPU terrain pool shaders unavailable";return false;}
            if(!source.TryBeginGpuRetirementTracking(out var tracker,out reason)){return false;}int consumer=0;bool acquired=false;
            try{
                if(!source.TryCreateGpuGeometryConsumer(out consumer,out _,out reason)){tracker.CloseAfterGpuFence();return false;}acquired=true;
                pool=new PlanetGpuTerrainPool(source,tracker,consumer,lifetime,geometry);PlanetGpuTerrainDispatcher.Register(pool);return true;
            }catch(Exception e){if(acquired){source.ReleaseGpuGeometryConsumer(consumer);}tracker.CloseAfterGpuFence();reason=e.Message;return false;}
        }
        private VirtualGeometrySlotLifetimeBuffers ImportLifetime(RenderGraph graph)=>new VirtualGeometrySlotLifetimeBuffers(PlanetGpuRecordBuffer.Import(graph,Identity),PlanetGpuRecordBuffer.Import(graph,Ready),PlanetGpuRecordBuffer.Import(graph,Use),PlanetGpuRecordBuffer.Import(graph,Safety));
        private void Work(){if(work==ulong.MaxValue){throw new InvalidOperationException("GPU pool work identity exhausted");}work++;}
        private void Readback(RenderGraph graph,BufferHandle handle,Action<AsyncGPUReadbackRequest> result,Action release=null){
            var op=new Operation{Owner=this,Serial=work,Result=result,Release=release};operations.Add(op);PendingOperations++;
            using(var builder=graph.AddUnsafePass<Feedback>("VG pool completion",out var d)){
                d.Handle=handle;d.Operation=op;builder.UseBuffer(handle,AccessFlags.ReadWrite);builder.AllowPassCulling(false);
                builder.SetRenderFunc((Feedback data,UnsafeGraphContext context)=>context.cmd.RequestAsyncReadback((GraphicsBuffer)data.Handle,data.Operation.Complete));
            }
        }
        internal void HoldUntilContextCompletion(in View view,IDisposable retention){
            if(retention==null){throw new ArgumentNullException(nameof(retention));}
            if(IsRetiring||Error!=null||pendingFences>=MaximumPendingContexts||!Tracker.Current||!ReferenceEquals(view.Owner,this)||view.Frame!=PlanetGpuTerrainDispatcher.Frame){throw new InvalidOperationException("GPU view cannot acquire completion ownership");}
            foreach(var held in heldViews){if(ReferenceEquals(held.Retention,retention)){throw new ArgumentException("View retention already transferred");}}
            Work();heldViews.Add(new HeldView(work,retention));
        }
        private void ReleaseCoveredViews(){
            for(int i=heldViews.Count-1;i>=0;i--){if(heldViews[i].Serial<=completedFence){var held=heldViews[i];heldViews.RemoveAt(i);held.Retention.Dispose();}}
        }
        /// <summary>破棄されたGraphを再実行しないことをcallerが保証する。先行参照は実fenceまで保持する。</summary>
        internal void AbortRecording(string reason){
            if(IsDisposed){return;}Error=reason??"GPU view Graph aborted";IsRetiring=true;retirementRequested=false;
            if(work<=completedFence){Work();}queuedFence=completedFence;recoveryFence=true;
        }
        internal bool TryPrepare(RenderGraph graph,PlanetGpuRecordBuffer selection,out View view,out string reason){
            view=default;reason=null;
            if(IsRetiring||IsDisposed||!Tracker.Current||Error!=null){reason=Error??"GPU terrain pool retired";return false;}
            if(pendingFences>=MaximumPendingContexts){reason="GPU context completion budget busy";return false;}
            uint frame=PlanetGpuTerrainDispatcher.Frame;Work();view=new View(this,graph,frame);
            if(!initialized){VirtualGeometrySlotLifetimeGraph.Initialize(graph,lifetimeShader,in view.Lifetime,Epoch);}
            VirtualGeometrySlotLifetimeGraph.BeginFrame(graph,lifetimeShader,in view.Lifetime,Epoch,frame);
            if(patchPending){return true;}
            if(!Source.TryGetGpuGeometryPatch(consumer,out var patch,out reason)){Error=reason;return false;}
            if(initialized&&patch.Entries.Length==0){return true;}
            var words=PlanetGpuGeometryGraph.EncodePatch(patch.Entries);var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,words.Length,4);input.SetData(words);
            try{
                var status=PlanetGpuGeometryGraph.Record(graph,geometryShader,PlanetGpuRecordBuffer.Import(graph,input),patch.Entries.Length,view.Geometry,view.Lifetime.Ready,selection,Epoch,!initialized,view.Lifetime);
                patchPending=true;initialized=true;
                Readback(graph,status,request=>{
                    {
                        if(IsRetiring||!Tracker.Current){return;}
                        if(request.hasError){Error="GPU geometry status readback failed";return;}var data=request.GetData<uint>();
                        if(data.Length!=4||data[0]!=0||data[1]!=(uint)patch.Entries.Length||data[2]!=Epoch||data[3]!=(uint)patch.Entries.Length){Error="GPU geometry patch status rejected";return;}
                        if(!Source.AcknowledgeGpuGeometryPatch(consumer,patch)){Error="GPU geometry patch owner retired";}
                    }
                },()=>{metadataCallbacks++;input.Dispose();patchPending=false;});return true;
            }catch{input.Dispose();Error="GPU geometry recording failed";throw;}
        }
        /// <summary>record/slot/親の参照を同じGraphでmarkする。callerはこのviewの描画すべてをcontext末尾より前に記録する。</summary>
        internal void MarkUsage(RenderGraph graph,in View view,PlanetGpuRecordBuffer references,PlanetGpuRecordBuffer state){
            if(IsRetiring||!Tracker.Current||!ReferenceEquals(view.Owner,this)||!ReferenceEquals(view.Graph,graph)||view.Frame!=PlanetGpuTerrainDispatcher.Frame){throw new InvalidOperationException("GPU pool view stale");}
            Work();VirtualGeometrySlotLifetimeGraph.Mark(graph,lifetimeShader,in view.Lifetime,Epoch,view.Frame,references,state);
        }
        internal void RequestRetirement(int offers=128,int scan=512){
            if(offers<1||offers>4096||scan<1||scan>4096){throw new ArgumentOutOfRangeException();}
            if(IsRetiring||IsDisposed||Error!=null){return;}offerLimit=offers;scanLimit=scan;retirementRequested=true;
        }
        internal bool NeedsTail=>!IsDisposed&&((work>queuedFence&&(pendingFences<MaximumPendingContexts||recoveryFence))||(initialized&&!queryPending&&!IsRetiring&&Error==null&&pendingFences<MaximumPendingContexts&&(retirementRequested||Tracker.Pending?.Stage==1)));
        internal void RecordAfterCameras(RenderGraph graph,uint frame){
            if(IsDisposed){return;}if(!Tracker.Current){Dispose();if(IsDisposed){return;}}
            var life=ImportLifetime(graph);
            if(initialized&&!IsRetiring&&!queryPending&&Error==null&&pendingFences<MaximumPendingContexts){
                VirtualGeometrySlotLifetimeGraph.BeginFrame(graph,lifetimeShader,in life,Epoch,frame);
                var batch=Tracker.Pending;bool cancel=batch!=null&&batch.Stage==1;
                if(batch==null&&retirementRequested){
                    retirementRequested=false;Source.TryCreateGpuRetirementBatch(Tracker,offerLimit,scanLimit,out batch,out string reason);LastRetirementReason=reason;
                }
                if(batch!=null&&(cancel||batch.Stage==0)){
                    var offers=cancel?batch.Cancellations:batch.BuildOffers();var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,offers.Length),16);input.SetData(offers);
                    Work();var result=VirtualGeometrySlotLifetimeGraph.Query(graph,lifetimeShader,in life,Epoch,frame,batch.Serial,1,PlanetGpuRecordBuffer.Import(graph,input),offers.Length,cancel);queryPending=true;
                    Readback(graph,result,request=>{
                        {
                            if(IsRetiring||!Tracker.Current){return;}uint[] words=request.hasError?null:request.GetData<uint>().ToArray();bool accepted;string reason;
                            if(cancel){accepted=Source.CompleteGpuRetirementCancellationAfterFence(batch,words,out reason);}
                            else{accepted=Source.CompleteGpuRetirementAfterFence(batch,words,request.hasError,out int released,out _,out reason);LastReleasedCount=released;}
                            LastRetirementReason=reason;if(!accepted){Error=reason??"GPU retirement failed";}LastCompletedBatchSerial=batch.Serial;
                        }
                    },()=>{queryCallbacks++;input.Dispose();queryPending=false;});
                }
            }
            if(work<=queuedFence){TryFinalize();return;}
            if(pendingFences>=MaximumPendingContexts&&!recoveryFence){return;}
            ulong serial=work;queuedFence=serial;pendingFences++;recoveryFence=false;
            Readback(graph,life.Safety,request=>{
                if(request.hasError){Error="GPU context completion unproven after readback failure";return;}
                completedFence=Math.Max(completedFence,serial);ReleaseCoveredViews();
                if(initialized&&!IsRetiring){var data=request.GetData<uint>();if(data.Length!=4||data[0]!=0||data[2]!=Epoch||data[3]!=0x56474c46u){Error="GPU slot usage safety rejected";}}
            },()=>{fenceCallbacks++;pendingFences--;});
        }
        internal void Fail(string reason){Error=reason;}
        public void Dispose(){if(IsDisposed){return;}IsRetiring=true;retirementRequested=false;TryFinalize();}
        private void TryFinalize(){
            if(!IsRetiring||IsDisposed||completedFence<work||finalizing){return;}finalizing=true;
            try{
                // 表ごと破棄する場合だけ、実fenceが覆った未通知operationを回収できる。
                foreach(var op in operations.ToArray()){if(op.Serial<=completedFence){op.Abandon();}}
                ReleaseCoveredViews();if(PendingOperations!=0){return;}
                IsDisposed=true;Tracker.DiscardTablesAndCloseAfterGpuFence();Source.ReleaseGpuGeometryConsumer(consumer);
                Geometry.Dispose();Safety.Dispose();Use.Dispose();Ready.Dispose();Identity.Dispose();PlanetGpuTerrainDispatcher.Unregister(this);
            }finally{finalizing=false;}
        }
    }
    /// <summary>全camera後の同一queueへ退避と完了readbackを置く。通常frameに全cut readbackを追加しない。</summary>
    internal static class PlanetGpuTerrainDispatcher{
        private static readonly List<PlanetGpuTerrainPool> owners=new List<PlanetGpuTerrainPool>();
        private static readonly List<PlanetGpuTerrainPool> scratch=new List<PlanetGpuTerrainPool>();
        private static RenderGraph graph;private static bool flushing;private static uint frame=1;
        static PlanetGpuTerrainDispatcher(){
            Application.quitting+=DrainForShutdown;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload+=DrainForShutdown;
#endif
        }
        /// <summary>提出済みGraphの終了専用。通常frame/OnDisableでは同期しない。</summary>
        internal static void DrainForShutdown(){
            if(owners.Count==0||flushing){return;}flushing=true;RenderGraph tail=null;CommandBuffer command=null;bool recording=false;
            try{
                var closing=owners.ToArray();foreach(var owner in closing){owner.Dispose();}AsyncGPUReadback.WaitAllRequests();
                if(owners.Count!=0){
                    tail=new RenderGraph("VG terrain shutdown completion");command=CommandBufferPool.Get("VG terrain shutdown completion");tail.BeginRecording(new RenderGraphParameters{commandBuffer=command,currentFrameIndex=Time.frameCount,scriptableRenderContext=default});recording=true;
                    RecordAfterCameras(tail);tail.EndRecordingAndExecute();recording=false;Graphics.ExecuteCommandBuffer(command);AsyncGPUReadback.WaitAllRequests();tail.EndFrame();
                }
                if(owners.Count!=0){Debug.LogError("VG terrain shutdown has unsubmitted Graph callbacks; resources remain quarantined");}
            }catch(Exception e){if(recording){tail.ResetGraphAndLogException(e);}Debug.LogException(e);}
            finally{tail?.Cleanup();if(command!=null){CommandBufferPool.Release(command);}flushing=false;if(owners.Count==0){graph?.Cleanup();graph=null;}}
        }
        internal static uint Frame=>frame;
        internal static int OwnerCount=>owners.Count;
        internal static int ContextSubmissions{get;private set;}
        internal static void Register(PlanetGpuTerrainPool owner){
            if(owners.Count==0){if(frame==uint.MaxValue){frame=1;}RenderPipelineManager.beginContextRendering+=Begin;RenderPipelineManager.endContextRendering+=End;}owners.Add(owner);
        }
        internal static void Unregister(PlanetGpuTerrainPool owner){
            owners.Remove(owner);if(owners.Count!=0){return;}RenderPipelineManager.beginContextRendering-=Begin;RenderPipelineManager.endContextRendering-=End;if(!flushing){graph?.Cleanup();graph=null;}
        }
        private static void Begin(ScriptableRenderContext context,List<Camera> cameras){
            if(frame==uint.MaxValue){foreach(var owner in owners){owner.Fail("GPU context frame exhausted; pool rebuild required");}return;}frame++;
        }
        internal static bool RecordAfterCameras(RenderGraph target){
            scratch.Clear();scratch.AddRange(owners);bool any=false;
            foreach(var owner in scratch){if(!owner.Tracker.Current){owner.Dispose();}if(owner.NeedsTail){owner.RecordAfterCameras(target,frame);any=true;}}return any;
        }
        private static void End(ScriptableRenderContext context,List<Camera> cameras){
            if(flushing){return;}bool needed=false;scratch.Clear();scratch.AddRange(owners);foreach(var owner in scratch){if(!owner.Tracker.Current){owner.Dispose();}if(owner.NeedsTail){needed=true;}}
            if(!needed){return;}flushing=true;var command=CommandBufferPool.Get("VG terrain context completion");bool recording=false;
            try{
                graph??=new RenderGraph("VG terrain end-context");graph.BeginRecording(new RenderGraphParameters{commandBuffer=command,currentFrameIndex=Time.frameCount,scriptableRenderContext=context});recording=true;
                RecordAfterCameras(graph);graph.EndRecordingAndExecute();recording=false;context.ExecuteCommandBuffer(command);context.Submit();ContextSubmissions++;graph.EndFrame();
            }catch(Exception e){if(recording){graph.ResetGraphAndLogException(e);}foreach(var owner in owners){owner.AbortRecording("GPU end-context recording failed: "+e.Message);}Debug.LogException(e);}
            finally{CommandBufferPool.Release(command);flushing=false;if(owners.Count==0){graph?.Cleanup();graph=null;}}
        }
    }
}
