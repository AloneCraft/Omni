using System;
using System.Collections.Generic;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>通常meshと同じStreamingControllerで、手続きpageを同じ要求/退避/転送状態機械へ接続する。</summary>
    internal sealed class VirtualGeometryGeometryPool:IVirtualGeometryPageUploader,IVirtualGeometryGeometryResidency,IDisposable{
        private readonly IVirtualGeometryGeometrySource source;
        /// <summary>頂点配列を持ち主の数で数えるストア(なければ null。配列は使い回されない)。pendingVertices / cpuVertices が持つ間は Retain する。</summary>
        private readonly IVirtualGeometryVertexRecycler recycler;
        private readonly VirtualGeometryStreamMetadata metadata;
        private readonly VirtualGeometryStreamingController controller;
        private readonly Dictionary<int,int> slots=new Dictionary<int,int>();
        private readonly Dictionary<int,Vector4> actualBounds=new Dictionary<int,Vector4>();
        private readonly GraphicsBuffer vertices,bounds;
        internal readonly VirtualGeometryConnectedPool Connected;
        private readonly Dictionary<int,VirtualGeometryPackedVertex[]> cpuVertices=new Dictionary<int,VirtualGeometryPackedVertex[]>();
        private readonly Dictionary<int,VirtualGeometryPackedVertex[]> pendingVertices=new Dictionary<int,VirtualGeometryPackedVertex[]>();
        private static readonly HashSet<VirtualGeometryGeometryPool> owners=new HashSet<VirtualGeometryGeometryPool>();
        private readonly int vertexCount,clustersPerMesh;
        private readonly Vector4[] boundsScratch;
        private readonly List<int>[] clusterVertices;
        private readonly long reservation;
        private readonly VirtualGeometrySourceLifetime lifetime=new VirtualGeometrySourceLifetime();
        private readonly GraphicsBuffer receipt;
        private readonly struct Receipt{
            public readonly long Id;
            public readonly UnityEngine.Rendering.AsyncGPUReadbackRequest Request;
            public Receipt(long id,UnityEngine.Rendering.AsyncGPUReadbackRequest request){Id=id;Request=request;}
        }
        private readonly List<Receipt> receipts=new List<Receipt>();
        private bool disposed;
        private long frame;
        private int canonicalFrame=-1,canonicalBudget;
        public VirtualGeometryGpuPage Page{get;}
        public VirtualGeometryStreamingStatistics Statistics=>controller.Statistics;
        public int Capacity=>controller.SlotCount;
        internal readonly int SourceEpoch;
        public bool Failed=>lifetime.Failed;
        public VirtualGeometryGeometryPool(IVirtualGeometryGeometrySource source,int capacity,long cpuBytes,int concurrency){
            this.source=source??throw new ArgumentNullException(nameof(source));this.recycler=source as IVirtualGeometryVertexRecycler;
            SourceEpoch=source.Epoch;
            var topology=source.Topology;vertexCount=topology.Vertices.Length;
            if(vertexCount==0||topology.MaterialCount!=1||source.CatalogCapacity<capacity||source.Roots.Count<1){throw new ArgumentException("Invalid procedural topology or catalog.");}
            clustersPerMesh=topology.Clusters.Length;boundsScratch=new Vector4[clustersPerMesh];
            clusterVertices=new List<int>[clustersPerMesh];
            for(int c=0;c<clustersPerMesh;c++){
                var used=new HashSet<int>();var cluster=topology.Clusters[c];
                for(uint j=0;j<cluster.IndexCount;j++){used.Add((int)topology.Indices[cluster.FirstIndex+j]);}
                clusterVertices[c]=new List<int>(used);
            }
            long bytesPerSlot=(long)vertexCount*(source is IVirtualGeometryConnectedMeshSource?28:32);
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.WebGPU){capacity=(int)Math.Min(capacity,128L*1024*1024/bytesPerSlot);}
            if(capacity<source.Roots.Count||!VirtualGeometryGpuBudget.TryReserve(bytesPerSlot*capacity,bytesPerSlot*source.Roots.Count,out reservation)){
                throw new InvalidOperationException("The geometry budget cannot hold every root.");
            }
            capacity=(int)(reservation/bytesPerSlot);
            try{
                var descriptors=new VirtualGeometryPageDescriptor[source.CatalogCapacity];
                for(int i=0;i<descriptors.Length;i++){descriptors[i]=new VirtualGeometryPageDescriptor{ByteCount=vertexCount*32,VertexCount=vertexCount,IndexCount=0};}
                var rootNodes=new VirtualGeometryHierarchyNode[source.Roots.Count+1];var links=new uint[source.Roots.Count];
                for(int i=0;i<source.Roots.Count;i++){rootNodes[i]=new VirtualGeometryHierarchyNode{PageId=(uint)source.Roots[i]};links[i]=(uint)i;}
                rootNodes[source.Roots.Count]=new VirtualGeometryHierarchyNode{PageId=0,FirstChild=0,ChildCount=(uint)links.Length,Level=1};
                metadata=new VirtualGeometryStreamMetadata{Pages=descriptors,Nodes=rootNodes,GroupLinks=links,Roots=new[]{(uint)source.Roots.Count},
                    Clusters=Array.Empty<VirtualGeometryCluster>(),MaxPageVertices=vertexCount,MaxPageIndices=0,FormatVersion=4};
                var settings=new VirtualGeometryStreamingSettings{GpuGeometryBudgetBytes=(long)capacity*metadata.SlotGeometryBytes,CpuCacheBudgetBytes=cpuBytes,
                    IoConcurrency=concurrency,TransferBytesPerFrame=(source is IVirtualGeometryConnectedMeshSource?3:4)*1024*1024,RequestQueueCapacity=1024};
                controller=new VirtualGeometryStreamingController(metadata,settings,source);
                bounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity*clustersPerMesh,16);
                if(source is IVirtualGeometryConnectedMeshSource){
                    vertices=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity*vertexCount*4,4);
                    Connected=new VirtualGeometryConnectedPool(capacity,vertexCount,vertices,bounds,clustersPerMesh,()=>lifetime.Submitted);
                    Page=Connected.Page(topology,topology);
                }else{
                    vertices=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity*vertexCount,32);Page=VirtualGeometryGpuPage.LoadDynamic(topology,vertices,bounds,clustersPerMesh);
                }
                Page.SupportsIndependentRefinement=true;
                receipt=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,4);receipt.SetData(new uint[]{1});
                UnityEngine.Rendering.RenderPipelineManager.endContextRendering+=OnContextEnded;
                owners.Add(this);
            }catch{if(Connected!=null){Connected.Dispose();}else{Page?.Dispose();}vertices?.Dispose();bounds?.Dispose();receipt?.Dispose();controller?.Dispose();VirtualGeometryGpuBudget.Release(reservation);throw;}
        }
        public bool IsReady(int id)=>slots.ContainsKey(id)&&controller.GetState(id)==VirtualGeometryPageState.Resident;
        /// <summary>
        /// 読み込み状態の版。group が常駐した(<see cref="Publish"/>)・外れた(<see cref="Invalidate"/>)ときに増える。
        /// streaming controller は、Resident への出入りを必ずこの 2 つで知らせるので、版が同じなら <see cref="IsReady"/> の答えも変わっていない。
        /// 描画器が、止まったカメラで選択をやり直すかどうかの判断に使う。
        /// </summary>
        internal int ResidencyVersion{get;private set;}
        public int Slot(int id)=>slots.TryGetValue(id,out int slot)?slot:-1;
        public bool TryBounds(int id,out Vector4 value)=>actualBounds.TryGetValue(id,out value);
        public void Request(int id,float priority){
            var state=controller.GetState(id);
            if(state==VirtualGeometryPageState.Missing||state==VirtualGeometryPageState.Cancelled||state==VirtualGeometryPageState.Queued){
                if(!source.Prepare(id,priority)){return;}
            }
            controller.Request(id,priority,frame);
        }
        public void Touch(int id,float priority){controller.Touch(id,priority,frame);}
        public void Tick(long frame){
            if(disposed||lifetime.Failed){return;}this.frame=frame;
            // 常駐する親の被覆を失わない。全てのrootを最優先で要求する。
            foreach(int root in source.Roots){Request(root,float.MaxValue);}
            foreach(int root in source.Roots){if(controller.GetState(root)==VirtualGeometryPageState.Queued&&!source.Prepare(root,float.MaxValue)){return;}}
            controller.Tick(frame,lifetime.Submitted,lifetime.Completed,this);
            Connected?.Collect(lifetime.Completed);
        }
        public int IndexBytes=>4;
        public int IndexUploadAlignment=>1;
        public void UploadVertices(int slot,int offset,VirtualGeometryPackedVertex[] payload,int sourceOffset,int count){
            if(Connected!=null){Connected.Upload(slot,offset,payload,sourceOffset,count);}else{vertices.SetData(payload,sourceOffset,slot*vertexCount+offset,count);}
            if(offset+count!=payload.Length){return;}
            if(Connected!=null){
                // 同じ配列を同じ slot へ置き直すときは数え直さない。別の配列が前に待っていたら、その持ち主を手放す。
                pendingVertices.TryGetValue(slot,out var previous);
                if(!ReferenceEquals(previous,payload)){recycler?.Retain(payload);pendingVertices[slot]=payload;if(previous!=null){recycler?.Release(previous);}}
            }
            Vector3 allLow=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue),allHigh=-allLow;
            for(int c=0;c<clustersPerMesh;c++){
                Vector3 low=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue),high=-low;
                foreach(int v in clusterVertices[c]){low=Vector3.Min(low,payload[v].Position);high=Vector3.Max(high,payload[v].Position);}
                Vector3 center=(low+high)*0.5f;float radius=0;
                foreach(int v in clusterVertices[c]){radius=Math.Max(radius,Vector3.Distance(center,payload[v].Position));}
                boundsScratch[c]=new Vector4(center.x,center.y,center.z,radius);allLow=Vector3.Min(allLow,low);allHigh=Vector3.Max(allHigh,high);
            }
            bounds.SetData(boundsScratch,0,slot*clustersPerMesh,clustersPerMesh);
            Vector3 middle=(allLow+allHigh)*0.5f;pendingBounds[slot]=new Vector4(middle.x,middle.y,middle.z,((allHigh-allLow)*0.5f).magnitude);
        }
        private readonly Dictionary<int,Vector4> pendingBounds=new Dictionary<int,Vector4>();
        public void UploadIndices(int slot,int offset,uint[] indices,int sourceOffset,int count){if(count!=0){throw new InvalidOperationException("The immutable topology owns indices.");}}
        public void Publish(int page,int slot,int generation){ResidencyVersion++;slots[page]=slot;actualBounds[page]=pendingBounds[slot];if(Connected!=null){cpuVertices.TryGetValue(page,out var previousCpu);cpuVertices[page]=pendingVertices[slot];pendingVertices.Remove(slot);if(previousCpu!=null){recycler?.Release(previousCpu);}Connected.Invalidate(page);}if(source is IVirtualGeometryGeometryBoundsSink sink){sink.SetPublishedBounds(page,pendingBounds[slot]);}}
        public void Invalidate(int page){ResidencyVersion++;slots.Remove(page);actualBounds.Remove(page);if(cpuVertices.Remove(page,out var removedCpu)){recycler?.Release(removedCpu);}Connected?.Invalidate(page);}
        internal VirtualGeometryPackedVertex[] CpuVertices(int page)=>cpuVertices.TryGetValue(page,out var data)?data:null;
        internal long RetainedCpuGeometryBytes{get{long total=0;foreach(var item in cpuVertices.Values){total+=(long)item.Length*32;}return total;}}
        internal long GeometryAllocationBytes=>reservation;
        internal int PatternCount=>Connected?.TemplateCount??1;
        internal int CanonicalBudget{get{if(canonicalFrame!=Time.frameCount){canonicalFrame=Time.frameCount;canonicalBudget=1024*1024;}return canonicalBudget;}}
        internal void ConsumeCanonicalBudget(int bytes){canonicalBudget=Math.Max(0,canonicalBudget-bytes);}
        private void OnContextEnded(UnityEngine.Rendering.ScriptableRenderContext context,List<Camera> cameras){
            if(disposed){return;}
            // 全Cameraのcommandが提出された後の同じgraphics queueで完了を確認する。geometry全体のreadbackは行わない。
            long submission=lifetime.Begin();
            for(int i=receipts.Count-1;i>=0;i--){
                Receipt prior=receipts[i];if(!prior.Request.done){continue;}
                lifetime.Complete(prior.Id,!prior.Request.hasError);receipts.RemoveAt(i);
            }
            receipts.Add(new Receipt(submission,UnityEngine.Rendering.AsyncGPUReadback.Request(receipt,r=>lifetime.Complete(submission,!r.hasError))));
        }
        public void Dispose(){
            if(disposed){return;}disposed=true;UnityEngine.Rendering.RenderPipelineManager.endContextRendering-=OnContextEnded;controller.Dispose();
            // Scene/Domain Reloadでcallbackの所有者を失う前に、このpool自身のreceiptだけをdrainする。
            foreach(var pending in receipts){
                var request=pending.Request;if(!request.done){request.WaitForCompletion();}
                // Domain reload can prevent the normal update-loop callback. Completion is idempotent.
                lifetime.Complete(pending.Id,!request.hasError);
            }
            receipts.Clear();
            long final=lifetime.Begin();var finalRequest=UnityEngine.Rendering.AsyncGPUReadback.Request(receipt);finalRequest.WaitForCompletion();lifetime.Complete(final,!finalRequest.hasError);
            lifetime.Stop(()=>{if(Connected!=null){Connected.Dispose();}else{Page.Dispose();}vertices.Dispose();bounds.Dispose();receipt.Dispose();source.Dispose();VirtualGeometryGpuBudget.Release(reservation);owners.Remove(this);});
        }
    }
}
