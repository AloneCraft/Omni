using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering.RenderGraphModule;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    internal readonly struct PlanetGpuIndexedDraw{
        internal readonly PlanetIndexedBatch Batch;
        internal readonly PlanetGpuRecordOutputHandles Records;
        internal readonly PlanetGpuDrawRecordView View;
        internal readonly PlanetGpuTerrainPool.View Pool;
        internal PlanetGpuIndexedDraw(PlanetIndexedBatch batch,in PlanetGpuRecordOutputHandles records,in PlanetGpuDrawRecordView view,in PlanetGpuTerrainPool.View pool){Batch=batch;Records=records;View=view;Pool=pool;}
    }
    public abstract partial class PlanetLayerSource{
        [SerializeField] private bool gpuTerrainRecords;
        /// <summary>CPUの準備済みcutをseedし、通常FeatureでGPU record/count描画を使う。全階層のGPU選択は別工程。</summary>
        public bool GpuTerrainRecords{get=>gpuTerrainRecords;set{if(gpuTerrainRecords==value){return;}gpuTerrainRecords=value;ClearIndexedGpu();drawSet?.Invalidate();}}
        public string GpuTerrainRecordReason{get;private set;}
        public long GpuTerrainRecordings{get;private set;}
        public long GpuTerrainRecordFallbacks{get;private set;}
        private PlanetGpuTerrainPool indexedGpuPool;
        private ComputeShader indexedRecordShader,indexedUsageShader;
        private uint indexedGpuStamp;

        private sealed class GpuAnchorPlan{
            internal readonly Dictionary<PlanetCellKey,uint> Indices=new Dictionary<PlanetCellKey,uint>();
            internal readonly List<PlanetCellKey> Keys=new List<PlanetCellKey>();
            internal readonly uint[] NodeAnchors;internal ulong Revision;
            internal GpuAnchorPlan(int capacity){NodeAnchors=new uint[capacity];}
            internal void Build(IndexedState state,PlanetCellKey[] keys){
                Indices.Clear();Keys.Clear();
                for(int i=0;i<state.Count;i++){
                    var key=PlanetGpuAnchor.SharedKey(keys[state.Slots[i]]);
                    if(!Indices.TryGetValue(key,out uint index)){index=(uint)Keys.Count;Indices.Add(key,index);Keys.Add(key);}NodeAnchors[i]=index;
                }
                Revision=state.Revision;
            }
        }
        private sealed class GpuIndexedEntry:IDisposable{
            internal readonly PlanetGpuViewResources Resources;
            internal readonly PlanetIndexedBatch Prepass;
            internal readonly GraphicsBuffer Cut,Anchors,Morph,Exact,Selection,ActiveState;
            internal readonly PlanetGpuFrontierNode[] Nodes;
            internal readonly PlanetGpuDrawAnchor[] AnchorData;
            internal readonly Vector4[] MorphData;
            internal readonly PlanetGpuExactOrigin[] ExactData;
            internal readonly uint[] SelectionData=new uint[20],ActiveData=new uint[6];
            internal int Readers,AnchorCount;internal bool Retired,Valid;
            internal uint Context;internal ulong Revision;internal RenderGraph Graph;
            internal PlanetGpuRecordOutputHandles Output;internal PlanetGpuDrawRecordView DrawView;internal PlanetGpuTerrainPool.View PoolView;
            internal GpuIndexedEntry(int n,int capacity,int anchorCapacity){
                Nodes=new PlanetGpuFrontierNode[capacity];AnchorData=new PlanetGpuDrawAnchor[anchorCapacity];MorphData=new Vector4[capacity];ExactData=new PlanetGpuExactOrigin[capacity];
                var inputs=new List<GraphicsBuffer>();PlanetIndexedBatch batch=null;
                GraphicsBuffer Buffer(int count,int stride){var b=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,stride);inputs.Add(b);return b;}
                try{
                    batch=new PlanetIndexedBatch(n,capacity,capacity,128L*1024*1024);Prepass=new PlanetIndexedBatch(n,capacity,capacity,128L*1024*1024);
                    Cut=Buffer(capacity,48);Anchors=Buffer(anchorCapacity,96);Morph=Buffer(capacity,16);Exact=Buffer(capacity,32);Selection=Buffer(20,4);ActiveState=Buffer(6,4);
                    Resources=new PlanetGpuViewResources(batch,inputs.ToArray());
                }catch{Prepass?.Dispose();batch?.Dispose();foreach(var b in inputs){b.Dispose();}throw;}
            }
            private sealed class Retention:IDisposable{
                private GpuIndexedEntry entry;private IDisposable forward,prepass;
                internal Retention(GpuIndexedEntry entry,IDisposable forward,IDisposable prepass){this.entry=entry;this.forward=forward;this.prepass=prepass;}
                public void Dispose(){var e=entry;if(e==null){return;}entry=null;try{forward.Dispose();}finally{try{prepass.Dispose();}finally{e.Readers--;}}forward=null;prepass=null;}
            }
            internal IDisposable Retain(){
                if(Retired){throw new ObjectDisposedException(nameof(GpuIndexedEntry));}var a=Resources.Retain();
                try{var b=Prepass.RetainBuffers();Readers++;return new Retention(this,a,b);}catch{a.Dispose();throw;}
            }
            public void Dispose(){if(Retired){return;}Retired=true;Valid=false;Resources.Dispose();Prepass.Dispose();}
        }
        private bool RejectIndexedGpu(string reason){GpuTerrainRecordReason=reason;GpuTerrainRecordFallbacks++;return false;}
        private void ClearIndexedGpu(){
            foreach(var state in indexedStates.Values){foreach(var e in state.GpuEntries){e.Dispose();}state.GpuEntries.Clear();}
            indexedGpuPool?.Dispose();indexedGpuPool=null;
        }
        private void AbortIndexedGpu(string reason){GpuTerrainRecordReason=reason;indexedGpuPool?.AbortRecording(reason);}

        private void UploadIndexedGpuSeed(GpuIndexedEntry entry,IndexedState state,uint stamp){
            if(entry.Readers!=0||entry.Retired){throw new InvalidOperationException("GPU indexed entry still in flight");}
            entry.Valid=false;int count=state.Count;uint epoch=indexedGpuPool.Epoch;float extent=selector.Extent>0?selector.Extent:selector.Radius;
            var plan=state.AnchorPlan;entry.AnchorCount=plan.Keys.Count;
            for(int a=0;a<entry.AnchorCount;a++){
                var key=plan.Keys[a];var frame=selector.Frame(in key);
                if(!frame.Direction.TryToFloat3(out float3 direction)||!LogicalVector3.TrySubtract(in frame.Origin,in state.DrawOrigin,out var delta)||!delta.TryToFloat3(out float3 relative)){
                    throw new InvalidOperationException("GPU shared anchor Logical placement unavailable");
                }
                entry.AnchorData[a]=new PlanetGpuDrawAnchor{Sphere=new PlanetGpuAnchor{Key=PlanetGpuKey.FromKey(key),TangentRadiusAngle=new Vector4(frame.ApproximateTangent.x,frame.ApproximateTangent.y,extent,Mathf.PI*.5f*Mathf.Pow(2,-key.Level))},
                    FromDrawShift=new Vector4(relative.x,relative.y,relative.z,frame.HeightShift),Direction=new Vector4(direction.x,direction.y,direction.z,0)};
            }
            for(int i=0;i<count;i++){
                int slot=state.Slots[i];var key=keyBySlot[slot];var record=state.Records[slot];
                entry.Nodes[i]=new PlanetGpuFrontierNode{Key=PlanetGpuKey.FromKey(key),Slot=(uint)slot,Generation=(uint)slotVersion[slot],Anchor=plan.NodeAnchors[i]};
                entry.MorphData[i]=record.Morph;
                if(key.Level==0||pinned.Contains(key)){
                    entry.ExactData[slot]=new PlanetGpuExactOrigin{FromDraw=new Vector4(record.OriginPadding.x,record.OriginPadding.y,record.OriginPadding.z,0),Identity=new uint4((uint)slotVersion[slot],epoch,stamp,stamp)};
                }
            }
            entry.Resources.Batch.UploadFrom(state.Batch);
            entry.Cut.SetData(entry.Nodes,0,0,count);entry.Anchors.SetData(entry.AnchorData,0,0,entry.AnchorCount);entry.Morph.SetData(entry.MorphData,0,0,count);entry.Exact.SetData(entry.ExactData);
            Array.Clear(entry.SelectionData,0,20);entry.SelectionData[5]=(uint)count;entry.SelectionData[6]=1;entry.SelectionData[12]=epoch;entry.SelectionData[13]=stamp;entry.SelectionData[14]=1;entry.SelectionData[15]=stamp;
            entry.Selection.SetData(entry.SelectionData);
            entry.ActiveData[0]=(uint)count;entry.ActiveData[1]=epoch;entry.ActiveData[2]=stamp;entry.ActiveData[3]=1;entry.ActiveData[4]=stamp;entry.ActiveData[5]=1;entry.ActiveState.SetData(entry.ActiveData);
        }

        private bool TryPrepareGpuIndexed(IndexedState state,RenderGraph graph,bool prepass,out PlanetGpuIndexedDraw draw){
            draw=default;if(!gpuTerrainRecords){return false;}
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){return RejectIndexedGpu("GPU terrain record support unavailable");}
            if(state.Count<1||indexedGpuStamp==uint.MaxValue){return RejectIndexedGpu("Empty cut or GPU view stamp exhausted");}
            if(indexedGpuPool!=null&&(indexedGpuPool.IsRetiring||indexedGpuPool.Error!=null||!indexedGpuPool.Tracker.Current)){
                indexedGpuPool.Dispose();if(!indexedGpuPool.IsDisposed){return RejectIndexedGpu("GPU pool retirement pending");}indexedGpuPool=null;
            }
            if(indexedGpuPool==null&&!PlanetGpuTerrainPool.TryCreate(this,out indexedGpuPool,out string reason)){return RejectIndexedGpu(reason);}
            uint context=PlanetGpuTerrainDispatcher.Frame;
            foreach(var cached in state.GpuEntries){
                if(cached.Valid&&ReferenceEquals(cached.PoolView.Owner,indexedGpuPool)&&cached.Context==context&&cached.Revision==state.Revision&&ReferenceEquals(cached.Graph,graph)){
                    if(prepass){state.GpuPrepassRecordings++;}else{state.GpuForwardRecordings++;}
                    draw=new PlanetGpuIndexedDraw(prepass?cached.Prepass:cached.Resources.Batch,in cached.Output,in cached.DrawView,in cached.PoolView);return true;
                }
            }
            if(indexedGpuPool.MetadataPending){return RejectIndexedGpu("GPU geometry metadata acknowledgement pending");}
            if(indexedGpuPool.PendingContextFences>=PlanetGpuTerrainPool.MaximumPendingContexts){return RejectIndexedGpu("GPU context completion budget busy");}
            // Unityのnative参照を失ったwrapperも再取得する。C#の??=はUnityのnull判定を通らない。
            if(indexedRecordShader==null){indexedRecordShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainRecords");}
            if(indexedUsageShader==null){indexedUsageShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainUsage");}
            if(indexedRecordShader==null||indexedUsageShader==null){return RejectIndexedGpu("GPU terrain record shader unavailable");}
            state.AnchorPlan??=new GpuAnchorPlan(PoolCapacity);if(state.AnchorPlan.Revision!=state.Revision){state.AnchorPlan.Build(state,keyBySlot);}
            int anchors=state.AnchorPlan.Keys.Count,anchorCapacity=Math.Min(PoolCapacity,Mathf.NextPowerOfTwo(anchors));
            GpuIndexedEntry entry=null;int available=-1;for(int i=0;i<state.GpuEntries.Count;i++){var e=state.GpuEntries[i];if(e.Readers==0&&!e.Retired){entry=e;available=i;break;}}
            if(entry!=null&&entry.Anchors.count<anchors){entry.Dispose();entry=new GpuIndexedEntry(Layout.CellQuads,PoolCapacity,anchorCapacity);state.GpuEntries[available]=entry;}
            if(entry==null){if(state.GpuEntries.Count>=2){return RejectIndexedGpu("GPU view ring busy");}entry=new GpuIndexedEntry(Layout.CellQuads,PoolCapacity,anchorCapacity);state.GpuEntries.Add(entry);}
            entry.Resources.Batch.CollectDrawDiagnostics=CollectDrawDiagnostics;
            uint stamp=++indexedGpuStamp;UploadIndexedGpuSeed(entry,state,stamp);
            IDisposable retention=entry.Retain();bool transferred=false;PlanetGpuTerrainPool.View poolView=default;
            try{
                var selectionBuffer=PlanetGpuRecordBuffer.Import(graph,entry.Selection);
                bool prepared=indexedGpuPool.TryPrepare(graph,selectionBuffer,out poolView,out string error);
                if(poolView.Owner!=null){indexedGpuPool.HoldUntilContextCompletion(in poolView,retention);transferred=true;}
                if(!prepared){return RejectIndexedGpu(error);}
                var batch=entry.Resources.Batch;
                var output=new PlanetGpuRecordOutputHandles(PoolCapacity,graph.CreateBuffer(new BufferDesc(PoolCapacity,64){name="VG live GPU record candidate"}),
                    PlanetGpuRecordBuffer.Import(graph,batch.CellRecords),PlanetGpuRecordBuffer.Import(graph,batch.SelectedSlots),PlanetGpuRecordBuffer.Import(graph,entry.ActiveState));
                var input=new PlanetGpuRecordInputHandles{Cut=PlanetGpuRecordBuffer.Import(graph,entry.Cut),Anchors=PlanetGpuRecordBuffer.Import(graph,entry.Anchors),Geometry=poolView.Geometry,Ready=poolView.Lifetime.Ready,Morph=PlanetGpuRecordBuffer.Import(graph,entry.Morph),Exact=PlanetGpuRecordBuffer.Import(graph,entry.Exact),SelectionState=selectionBuffer};
                var view=new PlanetGpuDrawRecordView(PoolCapacity,PoolCapacity,entry.AnchorCount,PoolCapacity,Layout.CellQuads,MaximumLevel,selector.Extent>0?1:0,indexedGpuPool.Epoch,stamp,1,stamp);
                PlanetGpuRecordGraph.Record(graph,indexedRecordShader,in input,in output,in view);
                var usage=PlanetGpuRecordUsageGraph.Record(graph,indexedUsageShader,output.SlotsBuffer,output.StateBuffer,poolView.Geometry,view.Epoch,view.View,view.AnchorRevision);
                indexedGpuPool.MarkUsage(graph,in poolView,usage.References,usage.State);indexedGpuPool.RequestRetirement();
                entry.Output=output;entry.DrawView=view;entry.PoolView=poolView;entry.Context=context;entry.Revision=state.Revision;entry.Graph=graph;entry.Valid=true;
                GpuTerrainRecordReason=null;GpuTerrainRecordings++;if(prepass){state.GpuPrepassRecordings++;}else{state.GpuForwardRecordings++;}draw=new PlanetGpuIndexedDraw(prepass?entry.Prepass:batch,in output,in view,in poolView);return true;
            }catch(Exception error){
                if(!transferred&&poolView.Owner!=null&&!indexedGpuPool.IsRetiring){indexedGpuPool.HoldUntilContextCompletion(in poolView,retention);transferred=true;}
                AbortIndexedGpu("GPU terrain record preparation failed: "+error.Message);throw;
            }finally{if(!transferred){retention.Dispose();}}
        }
    }
}
