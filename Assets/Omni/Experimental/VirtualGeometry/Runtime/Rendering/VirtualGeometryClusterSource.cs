using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualGeometry.World;

namespace VirtualizedGeometry{
    /// <summary>
    /// 実行時に Cell(slot)の頂点を作って持つ供給元の基底(球など。頂点が Cell ごとに違う地形)。slot の頂点は CPU が作り、pool の頂点 buffer(32 B の頂点を slot ごとに並べる)と、
    /// cluster の bounds の表(<see cref="PlanarGridPage.ClusterCount"/> 個の球を slot ごとに並べる)へ書く。描画は、派生クラスがメッシュ版 VG の描画(<see cref="VirtualGeometryRenderFeature"/>)へ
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
        private readonly Stack<int> freeSlots=new Stack<int>();
        private bool[] ready;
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
            if(SystemInfo.graphicsDeviceType!=GraphicsDeviceType.WebGPU){return slots;}
            long vertexBytes=Math.Max(1L,(long)gridLayout.SlotVertexCount*VirtualGeometryPackedVertex.Stride);
            return (int)Math.Max(1L,Math.Min(slots,WebGpuBindingLimitBytes/vertexBytes));
        }
        public int GenerationBudget{get=>this.generationBudget;set=>this.generationBudget=Mathf.Max(1,value);}
        /// <summary>生成を待っているslot数。</summary>
        public int PendingGeneration=>this.pending.Count;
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
        /// 生成を予約した slot の頂点を作り、<see cref="StoreSlot"/> で pool へ書く(CPU で作る供給元)。
        /// </summary>
        protected abstract void GenerateSlots(IReadOnlyList<int> slots);

        protected VirtualGeometryGridLayout Layout=>this.layout;
        /// <summary>pool の頂点 buffer(32 B の頂点。slot の頂点は slot × 1 slot の頂点数 から並ぶ)。pool が無ければ null。</summary>
        internal GraphicsBuffer PoolVertices=>this.poolVertices;
        /// <summary>pool の cluster の bounds の表(slot ごとに <see cref="PlanarGridPage.ClusterCount"/> 個の float4: 中心 xyz、半径 w。slot の頂点の原点からの相対位置)。</summary>
        internal GraphicsBuffer ClusterBounds=>this.clusterBounds;

        /// <summary>slot の頂点(VirtualGeometryPackedVertex、slot内配置はLayout)を pool へ書き、cluster の bounds を求めて表へ書く。</summary>
        protected void StoreSlot(int slot,VirtualGeometryPackedVertex[] vertices){
            if(this.poolVertices==null||slot<0||slot>=this.capacity){return;}
            int count=this.layout.SlotVertexCount;
            if(vertices==null||vertices.Length<count){throw new ArgumentException("頂点の数が slot の頂点数に足りません。",nameof(vertices));}
            this.poolVertices.SetData(vertices,0,slot*count,count);
            PlanarGridPage.ComputeClusterBounds(vertices,0,this.boundsScratch);
            this.clusterBounds.SetData(this.boundsScratch,0,slot*PlanarGridPage.ClusterCount,PlanarGridPage.ClusterCount);
        }

        protected bool TryAllocateSlot(out int slot){
            slot=-1;
            if(this.poolVertices==null||this.freeSlots.Count==0){return false;}
            slot=this.freeSlots.Pop();
            this.ready[slot]=false;
            return true;
        }

        protected void ReleaseSlot(int slot){
            if(this.poolVertices==null||slot<0||slot>=this.capacity){return;}
            this.ready[slot]=false;
            if(this.pendingSet.Remove(slot)){this.pending.Remove(slot);}
            this.freeSlots.Push(slot);
        }

        protected void RequestGeneration(int slot){
            if(this.poolVertices==null||slot<0||slot>=this.capacity||this.pendingSet.Contains(slot)){return;}
            this.ready[slot]=false;this.pendingSet.Add(slot);this.pending.Add(slot);
        }

        /// <summary>
        /// 生成済みの slot を、描ける状態のまま作り直す(時間で動く頂点など)。まだ生成していない slot は、生成済みになるまで描けないまま(<see cref="RequestGeneration"/> と同じ)。
        /// </summary>
        protected void RequestRegeneration(int slot){
            if(this.poolVertices==null||slot<0||slot>=this.capacity||this.pendingSet.Contains(slot)){return;}
            this.pendingSet.Add(slot);this.pending.Add(slot);
        }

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

        protected virtual void OnEnable(){
            this.lastError=null;
            try{
                this.layout=this.CreateLayout();
                if(this.layout.CellQuads!=PlanarGridPage.CellQuads||this.layout.ClusterQuads!=PlanarGridPage.ClusterQuads){throw new InvalidOperationException("Cell の格子は "+PlanarGridPage.CellQuads+" quad、cluster は "+PlanarGridPage.ClusterQuads+" quad に限ります。");}
                this.capacity=this.ResolveCapacity(this.layout);
                this.poolVertices=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(this.capacity*this.layout.SlotVertexCount),VirtualGeometryPackedVertex.Stride);
                this.clusterBounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(this.capacity*PlanarGridPage.ClusterCount),16);
            }catch(Exception error){
                this.lastError="cell poolを作れません: "+error.Message;Debug.LogError(this.lastError,this);
                this.poolVertices?.Dispose();this.poolVertices=null;this.clusterBounds?.Dispose();this.clusterBounds=null;this.capacity=0;
                return;
            }
            this.boundsScratch=new Vector4[PlanarGridPage.ClusterCount];
            this.ready=new bool[this.capacity];
            this.freeSlots.Clear();
            for(int slot=this.capacity-1;slot>=0;slot--){this.freeSlots.Push(slot);}
            RenderPipelineManager.beginContextRendering+=this.OnBeginContextRendering;
        }

        protected virtual void OnDisable(){
            RenderPipelineManager.beginContextRendering-=this.OnBeginContextRendering;
            this.unsupported.Clear();
            this.pending.Clear();this.pendingSet.Clear();this.generating.Clear();this.freeSlots.Clear();
            this.poolVertices?.Dispose();this.poolVertices=null;this.clusterBounds?.Dispose();this.clusterBounds=null;
            this.ready=null;this.capacity=0;
        }

        private void OnBeginContextRendering(ScriptableRenderContext context,List<Camera> cameras){
            if(this.poolVertices==null||this.pending.Count==0||Time.frameCount==this.lastGenerationFrame){return;}
            this.lastGenerationFrame=Time.frameCount;
            this.PrepareGenerationInputs(this.pending);
            int limit=this.generationBudget;
            this.generating.Clear();
            // 入力の揃った slot を、要求の順に予算まで取る(揃っていない slot は順番を保って残す)。
            for(int i=0;i<this.pending.Count&&this.generating.Count<limit;i++){
                int slot=this.pending[i];
                if(!this.IsGenerationInputReady(slot)){continue;}
                this.generating.Add(slot);
            }
            if(this.generating.Count==0){return;}
            for(int i=0;i<this.generating.Count;i++){this.pendingSet.Remove(this.generating[i]);this.pending.Remove(this.generating[i]);}
            try{
                this.GenerateSlots(this.generating);
            }catch(Exception error){
                this.lastError="cell の生成に失敗しました: "+error.Message;Debug.LogException(error,this);
                return;
            }
            // 頂点は GPU へ送り済み(同じ queue で後に描く)ので、この後の camera の描画では生成済みとして扱える。
            for(int i=0;i<this.generating.Count;i++){this.ready[this.generating[i]]=true;}
        }

        /// <summary>検証用。slot の頂点(配置は Layout)を同期 readback で返す。</summary>
        public VirtualGeometryPackedVertex[] ReadbackSlotVerticesForDiagnostics(int slot){
            int count=this.layout.SlotVertexCount;
            var result=new VirtualGeometryPackedVertex[count];
            this.poolVertices.GetData(result,0,slot*count,count);
            return result;
        }
    }
}
