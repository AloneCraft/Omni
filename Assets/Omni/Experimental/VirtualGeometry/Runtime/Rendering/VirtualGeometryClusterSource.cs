using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualGeometry.World;

namespace VirtualizedGeometry{
    /// <summary>
    /// 実行時に Cell(slot)の頂点を作って持つ供給元の基底(球など。頂点が Cell ごとに違う地形)。CPU uploadまたは所有権を持つGPU生成で、pool の頂点 buffer(32 B の頂点を slot ごとに並べる)と、
    /// cluster の bounds の表(layoutの格子と4辺に対応する球をslotごとに並べる)へ書く。描画は、派生クラスがメッシュ版 VG の描画(<see cref="VirtualGeometryRenderFeature"/>)へ
    /// 渡す instance で行う(階層・cull・選択は共通の単位格子の page、頂点と bounds は pool から)。
    /// slot の頂点は frame ごとに 1 回(beginContextRendering)、予算の範囲で生成する。生成済み(ready)の slot だけを描く。
    /// </summary>
    [ExecuteAlways]
    public abstract class VirtualGeometryClusterSource:MonoBehaviour{
        [SerializeField] private Material material;
        [SerializeField,Min(1)] private int poolCapacity=1024;
        [SerializeField,Min(1)] private int maximumDrawSlots=1024;
        [SerializeField,Min(1)] private int generationBudget=32;
        [SerializeField] private bool enableFrustumCulling=true;
        [SerializeField] private bool enableOcclusionCulling=true;

        private VirtualGeometryGridLayout layout;
        private GraphicsBuffer poolVertices;
        private GraphicsBuffer clusterBounds;
        private Vector4[] boundsScratch;
        private int capacity;
        private int clustersPerSlot;
        private readonly Stack<int> freeSlots=new Stack<int>();
        private bool[] ready;
        private bool[] allocated,quarantined,cpuPromotion,gpuGenerated;
        private ulong[] storedAttempt;
        private ulong generationAttempt;
        private int[] allocationVersions;
        private int allocationCounter;
        private uint poolEpoch;
        private PlanetGpuGenerationLeases deferredLeases;
        private readonly List<int> pending=new List<int>();
        private readonly HashSet<int> pendingSet=new HashSet<int>();
        private readonly List<int> generating=new List<int>();
        private readonly Dictionary<Camera,string> unsupported=new Dictionary<Camera,string>();
        private int lastGenerationFrame=-1;
        private string lastError;

        public Material Material{get=>this.material;set=>this.material=value;}
        public bool EnableFrustumCulling{get=>this.enableFrustumCulling;set=>this.enableFrustumCulling=value;}
        public bool EnableOcclusionCulling{get=>this.enableOcclusionCulling;set=>this.enableOcclusionCulling=value;}
        /// <summary>WebGPUの1つのstorage bufferのbindingの上限(既定の maxStorageBufferBindingSize、128 MiB)。</summary>
        private const long WebGpuBindingLimitBytes=128L*1024*1024;
        public int PoolCapacity=>this.capacity>0?this.capacity:this.poolCapacity;
        /// <summary>1 camera あたりの描画 slot の上限(設定の互換。可視 index の共有 buffer は instance の数に合わせて確保する)。</summary>
        public int MaximumDrawSlots=>this.maximumDrawSlots;

        /// <summary>実際に使う pool の slot 数。WebGPU では、頂点 buffer(slot 数 × 1 slot の頂点数 × 頂点の大きさ)が storage buffer の binding の上限(128 MiB)に収まる数までに減らす。</summary>
        private int ResolveCapacity(VirtualGeometryGridLayout gridLayout){
            int slots=this.poolCapacity;
            if(this.UsePackedTerrainStorage){return PlanetTerrainVertexPool.ResolveCapacity(slots,gridLayout.CellQuads,this.ExactTerrainStorageCapacity,SystemInfo.graphicsDeviceType==GraphicsDeviceType.WebGPU?WebGpuBindingLimitBytes:int.MaxValue*4L);}
            if(SystemInfo.graphicsDeviceType!=GraphicsDeviceType.WebGPU){return slots;}
            long vertexBytes=Math.Max(1L,(long)gridLayout.SlotVertexCount*VirtualGeometryPackedVertex.Stride);
            return (int)Math.Max(1L,Math.Min(slots,WebGpuBindingLimitBytes/vertexBytes));
        }
        public int GenerationBudget{get=>this.generationBudget;set=>this.generationBudget=Mathf.Max(1,value);}
        /// <summary>生成を待っているslot数。</summary>
        public int PendingGeneration=>this.pending.Count+(this.deferredLeases?.InFlightCount??0);
        protected PlanetGpuGenerationLeases DeferredGenerationLeases=>this.deferredLeases;
        protected virtual int GenerationVersion(int slot)=>this.allocationVersions[slot];
        /// <summary>割当中のslotのready変更。GPU選択の差分producerへ通知する。通常の描画はこの通知を待たない。</summary>
        protected virtual void OnSlotReadinessChanged(int slot){}
        protected virtual bool RequiresCpuGeneration(int slot)=>false;
        protected bool CpuPromotionRequired(int slot)=>this.cpuPromotion!=null&&slot>=0&&slot<this.cpuPromotion.Length&&this.cpuPromotion[slot];
        protected bool IsCpuGeometryReady(int slot)=>this.IsReady(slot)&&!this.gpuGenerated[slot]&&(this.PackedVertexStorage==null||this.PackedVertexStorage.IsExact(slot));
        /// <summary>空いているslot数。poolがまだ無いときは0。</summary>
        public int FreeSlots=>this.freeSlots.Count;
        /// <summary>直近の生成・描画で起きた設定エラー。無ければnull。</summary>
        public string LastError=>this.lastError;
        /// <summary>この camera で描けない理由。描けるならnull。</summary>
        public string UnsupportedReason(Camera camera){
            if(camera!=null&&this.unsupported.TryGetValue(camera,out string reason)){return reason;}
            return null;
        }
        protected void SetUnsupported(Camera camera,string reason){
            if(camera==null){return;}
            if(reason==null){this.unsupported.Remove(camera);}else{this.unsupported[camera]=reason;}
        }
        protected bool IsUnsupported(Camera camera)=>camera!=null&&this.unsupported.ContainsKey(camera);

        /// <summary>全slotが使うgridとclusterの配置。poolを作るときに1回だけ読む。</summary>
        protected abstract VirtualGeometryGridLayout CreateLayout();

        /// <summary>
        /// 生成を予約したslotを、<see cref="StoreSlot"/>でuploadするか、GPUのleaseを取得して完了後に公開する。
        /// </summary>
        protected abstract void GenerateSlots(IReadOnlyList<int> slots);

        protected virtual bool UsePackedTerrainStorage=>false;
        protected virtual int ExactTerrainStorageCapacity=>0;
        protected virtual Vector4 TerrainSlotFaceRange(int slot)=>default;
        protected PlanetTerrainVertexPool PackedVertexStorage{get;private set;}
        public bool PackedVertexStorageActive=>PackedVertexStorage!=null;
        public long TerrainVertexStorageBytes=>PackedVertexStorage!=null?PackedVertexStorage.GpuBytes+32:(long)(poolVertices?.count??0)*32;
        public long TerrainExactCpuBytes=>PackedVertexStorage?.ExactCpuBytes??0;
        public int TerrainExactSlotsUsed=>PackedVertexStorage?.ExactUsed??0;
        public string PackedStorageReason{get;private set;}
        protected float TerrainQuantizationPadding(int slot)=>PackedVertexStorage?.QuantizationPadding(slot)??0;
        internal GraphicsBuffer TerrainStorageWords=>PackedVertexStorage?.Words;
        internal GraphicsBuffer TerrainStorageRecords=>PackedVertexStorage?.Records;
        private bool CanCommitTerrainSlot(int slot){
            if(PackedVertexStorage==null||(!RequiresCpuGeneration(slot)&&!CpuPromotionRequired(slot))){return true;}
            if(PackedVertexStorage.IsExact(slot)||PackedVertexStorage.ExactUsed<PackedVertexStorage.ExactCapacity){PackedStorageReason=null;return true;}
            if(PackedVertexStorage.TryDemoteOne(s=>RequiresCpuGeneration(s)||CpuPromotionRequired(s)||deferredLeases.IsInFlight(s))){PackedStorageReason=null;return true;}
            PackedStorageReason="exact contact slot capacity exhausted";return false;
        }
        protected VirtualGeometryGridLayout Layout=>this.layout;
        /// <summary>pool の頂点 buffer(32 B の頂点。slot の頂点は slot × 1 slot の頂点数 から並ぶ)。pool が無ければ null。</summary>
        internal GraphicsBuffer PoolVertices=>this.poolVertices;
        /// <summary>旧poolのbufferを描画後queueの完了まで保持する。slotの書込み/退避を許可するtokenではない。</summary>
        internal bool TryRetainPoolBuffers(out IDisposable retention){
            retention=null;return this.poolVertices!=null&&this.deferredLeases!=null&&this.deferredLeases.TryRetainBuffers(out retention);
        }

        /// <summary>pool の cluster の bounds の表(slotごとにlayoutに応じた数のfloat4: 中心xyz、半径w。slotの原点からの相対位置)。</summary>
        internal GraphicsBuffer ClusterBounds=>this.clusterBounds;

        /// <summary>slot の頂点(VirtualGeometryPackedVertex、slot内配置はLayout)を pool へ書き、cluster の bounds を求めて表へ書く。</summary>
        protected void StoreSlot(int slot,VirtualGeometryPackedVertex[] vertices){
            if(this.poolVertices==null||slot<0||slot>=this.capacity){return;}
            if(this.deferredLeases.IsInFlight(slot)){throw new InvalidOperationException("Cannot overwrite a slot while GPU generation owns it.");}
            int count=this.layout.SlotVertexCount;
            if(vertices==null||vertices.Length<count){throw new ArgumentException("頂点の数が slot の頂点数に足りません。",nameof(vertices));}
            VirtualGeometryPackedVertex[] stored=vertices;
            if(this.PackedVertexStorage!=null){
                if(!this.PackedVertexStorage.TryStore(slot,vertices,RequiresCpuGeneration(slot)||CpuPromotionRequired(slot),TerrainSlotFaceRange(slot),(uint)this.GenerationVersion(slot),out stored,out string reason)){throw new InvalidOperationException(reason);}
            }else{this.poolVertices.SetData(vertices,0,slot*count,count);}
            PlanarGridPage.ComputeClusterBounds(stored,0,this.boundsScratch,this.layout);
            float padding=TerrainQuantizationPadding(slot);for(int c=0;c<this.boundsScratch.Length;c++){this.boundsScratch[c].w+=padding;}
            this.clusterBounds.SetData(this.boundsScratch,0,slot*this.clustersPerSlot,this.clustersPerSlot);
            this.cpuPromotion[slot]=false;this.gpuGenerated[slot]=false;this.storedAttempt[slot]=this.generationAttempt;
        }

        protected bool TryAllocateSlot(out int slot){
            slot=-1;
            if(this.poolVertices==null||this.freeSlots.Count==0){return false;}
            if(this.allocationCounter==int.MaxValue){this.lastError="slot allocation generation exhausted";return false;}
            slot=this.freeSlots.Pop();
            this.ready[slot]=false;this.allocated[slot]=true;this.quarantined[slot]=false;this.cpuPromotion[slot]=false;this.gpuGenerated[slot]=false;this.storedAttempt[slot]=0;
            this.allocationVersions[slot]=++this.allocationCounter;
            return true;
        }

        protected void ReleaseSlot(int slot){
            if(this.poolVertices==null||slot<0||slot>=this.capacity){return;}
            if(!this.allocated[slot]){return;}
            this.ready[slot]=false;this.allocated[slot]=false;this.OnSlotReadinessChanged(slot);this.PackedVertexStorage?.Release(slot);
            if(this.pendingSet.Remove(slot)){this.pending.Remove(slot);}
            if(this.deferredLeases.Cancel(slot)){this.quarantined[slot]=true;return;}
            this.freeSlots.Push(slot);
        }

        protected void RequestGeneration(int slot){
            if(this.poolVertices==null||slot<0||slot>=this.capacity||!this.allocated[slot]||this.pendingSet.Contains(slot)||this.deferredLeases.IsInFlight(slot)){return;}
            this.ready[slot]=false;this.pendingSet.Add(slot);this.pending.Add(slot);this.OnSlotReadinessChanged(slot);
        }

        /// <summary>
        /// 生成済みの slot を、描ける状態のまま作り直す(時間で動く頂点など)。まだ生成していない slot は、生成済みになるまで描けないまま(<see cref="RequestGeneration"/> と同じ)。
        /// </summary>
        protected void RequestRegeneration(int slot){
            if(this.poolVertices==null||slot<0||slot>=this.capacity||!this.allocated[slot]||this.pendingSet.Contains(slot)||this.deferredLeases.IsInFlight(slot)){return;}
            this.pendingSet.Add(slot);this.pending.Add(slot);
        }

        protected bool IsSlotGenerationPending(int slot)=>this.pendingSet.Contains(slot)||(this.deferredLeases?.IsInFlight(slot)??false)||this.CpuPromotionRequired(slot);

        protected bool IsReady(int slot){
            return this.poolVertices!=null&&slot>=0&&slot<this.capacity&&this.ready[slot];
        }

        /// <summary>
        /// 生成を待っている slot(要求の順)の、生成の入力を CPU で用意する(頂点を CPU で作る供給元。既定は何もしない)。
        /// 生成の直前、frame に 1 回だけ呼ぶ。用意できた slot は <see cref="IsGenerationInputReady"/> が true を返すこと。
        /// </summary>
        protected virtual void PrepareGenerationInputs(IReadOnlyList<int> pendingSlots){
        }

        /// <summary>slot の生成の入力が揃っているか(既定は true)。揃っていない slot は生成を次の frame へ送る。</summary>
        protected virtual bool IsGenerationInputReady(int slot){
            return true;
        }

        /// <summary>GPUへ書込みを予約する。完了まで未readyとし、接地・readyなslotはGPUへ渡さない。</summary>
        protected bool TryBeginDeferredGeneration(int slot,out PlanetGpuGenerationLease lease){
            lease=default;
            return this.poolVertices!=null&&slot>=0&&slot<this.capacity&&this.allocated[slot]&&
                this.deferredLeases.TryBegin(slot,this.GenerationVersion(slot),this.ready[slot],this.RequiresCpuGeneration(slot)||this.cpuPromotion[slot],out lease);
        }
        protected virtual void PollDeferredGenerationCompletions(){}
        protected virtual void OnDeferredSlotReady(int slot,in PlanetGpuGenerationResult result){}
        /// <summary>既にGPU生成済みの接地slotもCPUへ昇格する。準備中は親で覆い、CPUの準備完了を偽らない。</summary>
        protected void RequestCpuGeneration(int slot){
            if(this.poolVertices==null||slot<0||slot>=this.capacity||!this.allocated[slot]){return;}
            if(this.deferredLeases.RequireCpu(slot)){return;}
            if(this.gpuGenerated[slot]||(this.PackedVertexStorage!=null&&!this.PackedVertexStorage.IsExact(slot))){this.cpuPromotion[slot]=true;this.RequestGeneration(slot);}
        }
        /// <summary>ownerはdispatch時のpool。GPU完了が確定したcallbackからのみ呼ぶ。古いpoolも必ず自身のleaseを完了する。</summary>
        protected PlanetGpuGenerationCompletion CompleteDeferredGeneration(PlanetGpuGenerationLeases owner,in PlanetGpuGenerationLease lease,in PlanetGpuGenerationResult result,bool readbackFailed=false){
            bool current=ReferenceEquals(owner,this.deferredLeases)&&this.poolVertices!=null&&lease.Slot>=0&&lease.Slot<this.capacity;
            bool assigned=current&&this.allocated[lease.Slot];
            int version=assigned?this.GenerationVersion(lease.Slot):0;
            bool contact=assigned&&this.RequiresCpuGeneration(lease.Slot);
            var disposition=readbackFailed?owner.FailedAfterFence(in lease,version,this.poolEpoch,contact):owner.CompleteAfterFence(in lease,in result,version,this.poolEpoch,contact);
            if(!current){return disposition;}
            int slot=lease.Slot;
            if(disposition==PlanetGpuGenerationCompletion.PublishReady){
                try{this.OnDeferredSlotReady(slot,in result);this.gpuGenerated[slot]=true;this.storedAttempt[slot]=this.generationAttempt;this.ready[slot]=true;this.OnSlotReadinessChanged(slot);}
                catch{this.RequestGeneration(slot);throw;}
            }else if(disposition==PlanetGpuGenerationCompletion.Retry||(disposition==PlanetGpuGenerationCompletion.Stale&&assigned)){this.RequestGeneration(slot);}
            else if(disposition==PlanetGpuGenerationCompletion.PromoteCpu){this.cpuPromotion[slot]=true;this.RequestGeneration(slot);}
            else if(disposition==PlanetGpuGenerationCompletion.Released&&this.quarantined[slot]){this.quarantined[slot]=false;this.freeSlots.Push(slot);}
            return disposition;
        }

        protected virtual void OnEnable(){
            this.lastError=null;
            try{
                if(this.poolEpoch==uint.MaxValue){throw new InvalidOperationException("pool epoch exhausted");}
                this.poolEpoch++;
                this.layout=this.CreateLayout();
                this.clustersPerSlot=PlanarGridPage.ClusterCountFor(this.layout);
                this.capacity=this.ResolveCapacity(this.layout);
                if(this.UsePackedTerrainStorage){
                    this.PackedVertexStorage=new PlanetTerrainVertexPool(this.layout.CellQuads,this.capacity,Math.Min(this.capacity,this.ExactTerrainStorageCapacity),SystemInfo.graphicsDeviceType==GraphicsDeviceType.WebGPU?WebGpuBindingLimitBytes:int.MaxValue*4L);
                }
                this.poolVertices=new GraphicsBuffer(GraphicsBuffer.Target.Structured,this.UsePackedTerrainStorage?1:checked(this.capacity*this.layout.SlotVertexCount),VirtualGeometryPackedVertex.Stride);
                this.clusterBounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(this.capacity*this.clustersPerSlot),16);
            }catch(Exception error){
                this.lastError="cell poolを作れません: "+error.Message;Debug.LogError(this.lastError,this);
                this.PackedVertexStorage?.Dispose();this.PackedVertexStorage=null;this.poolVertices?.Dispose();this.poolVertices=null;this.clusterBounds?.Dispose();this.clusterBounds=null;this.capacity=0;this.layout=null;
                return;
            }
            this.boundsScratch=new Vector4[this.clustersPerSlot];
            this.ready=new bool[this.capacity];
            this.allocated=new bool[this.capacity];this.quarantined=new bool[this.capacity];this.cpuPromotion=new bool[this.capacity];this.gpuGenerated=new bool[this.capacity];this.storedAttempt=new ulong[this.capacity];this.allocationVersions=new int[this.capacity];
            this.deferredLeases=new PlanetGpuGenerationLeases(this.capacity,this.poolEpoch);
            this.freeSlots.Clear();
            for(int slot=this.capacity-1;slot>=0;slot--){this.freeSlots.Push(slot);}
            RenderPipelineManager.beginContextRendering+=this.OnBeginContextRendering;
        }

        protected virtual void OnDisable(){
            RenderPipelineManager.beginContextRendering-=this.OnBeginContextRendering;
            this.unsupported.Clear();
            this.pending.Clear();this.pendingSet.Clear();this.generating.Clear();this.freeSlots.Clear();
            var vertices=this.poolVertices;var bounds=this.clusterBounds;this.poolVertices=null;this.clusterBounds=null;
            var packed=this.PackedVertexStorage;this.PackedVertexStorage=null;
            Action release=()=>{try{vertices?.Dispose();}finally{try{bounds?.Dispose();}finally{packed?.Dispose();}}};
            if(this.deferredLeases!=null){this.deferredLeases.Retire(release);}else{release();}
            this.deferredLeases=null;this.allocated=null;this.quarantined=null;this.cpuPromotion=null;this.gpuGenerated=null;this.storedAttempt=null;this.allocationVersions=null;
            this.ready=null;this.capacity=0;
        }

        private void OnBeginContextRendering(ScriptableRenderContext context,List<Camera> cameras){
            if(this.poolVertices==null||Time.frameCount==this.lastGenerationFrame){return;}
            this.lastGenerationFrame=Time.frameCount;
            this.PollDeferredGenerationCompletions();
            if(this.pending.Count==0){return;}
            this.PrepareGenerationInputs(this.pending);
            int limit=this.generationBudget;
            this.generating.Clear();
            // 入力の揃った slot を、要求の順に予算まで取る(揃っていない slot は順番を保って残す)。
            for(int i=0;i<this.pending.Count&&this.generating.Count<limit;i++){
                int slot=this.pending[i];
                if(this.deferredLeases.IsInFlight(slot)){continue;}
                if(!this.IsGenerationInputReady(slot)||!this.CanCommitTerrainSlot(slot)){continue;}
                this.generating.Add(slot);
            }
            if(this.generating.Count==0){return;}
            for(int i=0;i<this.generating.Count;i++){this.pendingSet.Remove(this.generating[i]);this.pending.Remove(this.generating[i]);}
            try{
                if(this.generationAttempt==ulong.MaxValue){throw new InvalidOperationException("generation attempt exhausted");}
                this.generationAttempt++;
                this.GenerateSlots(this.generating);
            }catch(Exception error){
                this.lastError="cell の生成に失敗しました: "+error.Message;Debug.LogException(error,this);
                foreach(int slot in this.generating){
                    if(!this.allocated[slot]||this.deferredLeases.IsInFlight(slot)){continue;}
                    if(this.ready[slot]){this.RequestRegeneration(slot);}else{this.RequestGeneration(slot);}
                }
                return;
            }
            // この試行でCPU upload済みのslotだけ公開する。GPU書込み中は完了通知まで未readyを保つ。
            for(int i=0;i<this.generating.Count;i++){
                int slot=this.generating[i];if(!this.allocated[slot]||this.deferredLeases.IsInFlight(slot)){continue;}
                if(this.storedAttempt[slot]==this.generationAttempt){this.ready[slot]=true;this.OnSlotReadinessChanged(slot);continue;}
                this.lastError="generation returned without a CPU upload or GPU lease";Debug.LogError(this.lastError,this);
                if(this.ready[slot]){this.RequestRegeneration(slot);}else{this.RequestGeneration(slot);}
            }
        }

        /// <summary>検証用。slot の頂点(配置は Layout)を同期 readback で返す。</summary>
        public VirtualGeometryPackedVertex[] ReadbackSlotVerticesForDiagnostics(int slot){
            if(this.PackedVertexStorage!=null){return this.PackedVertexStorage.Readback(slot);}
            int count=this.layout.SlotVertexCount;
            var result=new VirtualGeometryPackedVertex[count];
            this.poolVertices.GetData(result,0,slot*count,count);
            return result;
        }
    }
}
