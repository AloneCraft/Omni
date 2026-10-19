using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualizedGeometry{
    /// <summary>
    /// 実行時にclusterを生成して描く供給元の基底。派生クラスはcameraごとに描くslot(cell)を選び、slotの頂点をGPUで書く。
    /// clusterのbounds計算、Frustum・HZBのcull、可視indexの詰め込み、描画はVirtualGeometryRenderFeatureが行う。
    /// slotの頂点はframeごとに1回(beginContextRendering)、予算の範囲で生成する。生成済み(ready)のslotだけを描く。
    /// </summary>
    [ExecuteAlways]
    public abstract class VirtualGeometryClusterSource:MonoBehaviour{
        [SerializeField] private Material material;
        [SerializeField,Min(1)] private int poolCapacity=1024;
        [SerializeField,Min(1)] private int maximumDrawSlots=1024;
        [SerializeField,Min(1)] private int generationBudget=32;
        [SerializeField] private bool enableFrustumCulling=true;
        [SerializeField] private bool enableOcclusionCulling=true;

        private VirtualGeometryClusterPool pool;
        private bool[] ready;
        private readonly List<int> pending=new List<int>();
        private readonly HashSet<int> pendingSet=new HashSet<int>();
        private readonly List<int> generating=new List<int>();
        private readonly Dictionary<Camera,VirtualGeometryClusterCameraState> cameraStates=new Dictionary<Camera,VirtualGeometryClusterCameraState>();
        private readonly Dictionary<Camera,string> unsupported=new Dictionary<Camera,string>();
        private readonly List<Camera> destroyedCameras=new List<Camera>();
        private readonly List<int> drawScratch=new List<int>();
        private GraphicsBuffer boundsSlots;
        private CommandBuffer generationCommands;
        private int lastGenerationFrame=-1;
        private string lastError;

        public Material Material{get=>this.material;set=>this.material=value;}
        public bool EnableFrustumCulling{get=>this.enableFrustumCulling;set=>this.enableFrustumCulling=value;}
        public bool EnableOcclusionCulling{get=>this.enableOcclusionCulling;set=>this.enableOcclusionCulling=value;}
        /// <summary>WebGPUの1つのstorage bufferのbindingの上限(既定の maxStorageBufferBindingSize、128 MiB)。</summary>
        private const long WebGpuBindingLimitBytes=128L*1024*1024;
        private int effectiveDrawSlots;
        public int PoolCapacity=>this.pool!=null?this.pool.Capacity:this.poolCapacity;
        public int MaximumDrawSlots=>this.effectiveDrawSlots>0?this.effectiveDrawSlots:this.maximumDrawSlots;

        /// <summary>
        /// 実際に使う pool の slot 数と、camera あたりの描画 slot 数。WebGPU では、頂点 buffer(slot 数 × 1 slot の頂点数 × 頂点の大きさ)と
        /// 可視 index buffer(描画 slot 数 × 1 slot の index 数 × 4 B)が、storage buffer の binding の上限(128 MiB)に収まる数までに減らす。
        /// 設定した数が上限以内なら(DX12 など)そのまま。
        /// </summary>
        private void ResolveCapacities(VirtualGeometryGridLayout layout,out int poolSlots,out int drawSlots){
            poolSlots=this.poolCapacity;drawSlots=this.maximumDrawSlots;
            if(SystemInfo.graphicsDeviceType!=GraphicsDeviceType.WebGPU){return;}
            long vertexBytes=Math.Max(1L,(long)layout.SlotVertexCount*VirtualGeometryPackedVertex.Stride);
            long indexBytes=Math.Max(1L,(long)layout.SlotIndexCount*4);
            poolSlots=(int)Math.Max(1L,Math.Min(poolSlots,WebGpuBindingLimitBytes/vertexBytes));
            drawSlots=(int)Math.Max(1L,Math.Min(drawSlots,WebGpuBindingLimitBytes/indexBytes));
        }
        public int GenerationBudget{get=>this.generationBudget;set=>this.generationBudget=Mathf.Max(1,value);}
        /// <summary>生成を待っているslot数。</summary>
        public int PendingGeneration=>this.pending.Count;
        /// <summary>空いているslot数。poolがまだ無いときは0。</summary>
        public int FreeSlots{get{if(this.pool==null){return 0;}return this.pool.FreeCount;}}
        /// <summary>直近の生成・描画で起きた設定エラー。無ければnull。</summary>
        public string LastError=>this.lastError;
        /// <summary>直近の描画で、このcameraが描けなかった理由。描けたならnull。</summary>
        public string UnsupportedReason(Camera camera){
            if(camera!=null&&this.unsupported.TryGetValue(camera,out string reason)){return reason;}
            return null;
        }

        /// <summary>全slotが使うgridとclusterの配置。poolを作るときに1回だけ読む。</summary>
        protected abstract VirtualGeometryGridLayout CreateLayout();

        /// <summary>
        /// このcameraで描くslotを選ぶ(既定の <see cref="SelectDraws"/> が使う。この GameObject の行列で1つの draw にする)。
        /// readyでないslotはRequestGenerationで生成を要求し、代わりに描けるslotを選ぶ。
        /// </summary>
        protected virtual void SelectSlots(in VirtualGeometryClusterView view,List<int> drawSlots){
        }

        /// <summary>
        /// このcameraで描く draw と slot を組み立てる。既定は world 空間で cull し、この GameObject の行列で1つの draw にする。
        /// slot ごとに行列が違う(Cell ごとの原点など)ときや、world 以外の空間で cull するときに上書きする。
        /// </summary>
        protected virtual void SelectDraws(in VirtualGeometryClusterView view,VirtualGeometryClusterDraws draws){
            Matrix4x4 matrix=this.transform.localToWorldMatrix;
            draws.Begin(matrix,matrix,null);
            this.drawScratch.Clear();
            this.SelectSlots(in view,this.drawScratch);
            for(int i=0;i<this.drawScratch.Count;i++){draws.Add(this.drawScratch[i]);}
        }

        /// <summary>slotの頂点(VirtualGeometryPackedVertex、slot内配置はLayout)をpoolVerticesへ書くGPU処理を記録する。</summary>
        protected abstract void RecordGeneration(CommandBuffer commands,GraphicsBuffer poolVertices,IReadOnlyList<int> slots);

        protected VirtualGeometryGridLayout Layout{get{if(this.pool==null){return null;}return this.pool.Layout;}}

        protected bool TryAllocateSlot(out int slot){
            slot=-1;
            if(this.pool==null||!this.pool.TryAllocate(out slot)){return false;}
            this.ready[slot]=false;
            return true;
        }

        protected void ReleaseSlot(int slot){
            if(this.pool==null||slot<0||slot>=this.pool.Capacity){return;}
            this.ready[slot]=false;
            if(this.pendingSet.Remove(slot)){this.pending.Remove(slot);}
            this.pool.Release(slot);
        }

        protected void RequestGeneration(int slot){
            if(this.pool==null||slot<0||slot>=this.pool.Capacity||this.pendingSet.Contains(slot)){return;}
            this.ready[slot]=false;this.pendingSet.Add(slot);this.pending.Add(slot);
        }

        /// <summary>
        /// 生成済みの slot を、描ける状態のまま作り直す(時間で動く頂点など)。作り直しは次の生成で、同じ queue の描画より前に行う。
        /// まだ生成していない slot は、生成済みになるまで描けないまま(<see cref="RequestGeneration"/> と同じ)。
        /// </summary>
        protected void RequestRegeneration(int slot){
            if(this.pool==null||slot<0||slot>=this.pool.Capacity||this.pendingSet.Contains(slot)){return;}
            this.pendingSet.Add(slot);this.pending.Add(slot);
        }

        protected bool IsReady(int slot){
            return this.pool!=null&&slot>=0&&slot<this.pool.Capacity&&this.ready[slot];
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
                VirtualGeometryGridLayout layout=this.CreateLayout();
                this.ResolveCapacities(layout,out int poolSlots,out this.effectiveDrawSlots);
                this.pool=new VirtualGeometryClusterPool(layout,poolSlots);
            }catch(Exception error){
                this.lastError="cluster poolを作れません: "+error.Message;Debug.LogError(this.lastError,this);
                this.pool=null;
                return;
            }
            this.ready=new bool[this.pool.Capacity];
            this.boundsSlots=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Mathf.Max(1,this.generationBudget),4);
            this.generationCommands=new CommandBuffer{name="Virtual Geometry Cluster Generation"};
            VirtualGeometryClusterSourceRegistry.Add(this);
            RenderPipelineManager.beginContextRendering+=this.OnBeginContextRendering;
        }

        protected virtual void OnDisable(){
            RenderPipelineManager.beginContextRendering-=this.OnBeginContextRendering;
            VirtualGeometryClusterSourceRegistry.Remove(this);
            foreach(VirtualGeometryClusterCameraState state in this.cameraStates.Values){state.Dispose();}
            this.cameraStates.Clear();this.unsupported.Clear();
            this.pending.Clear();this.pendingSet.Clear();this.generating.Clear();
            this.boundsSlots?.Dispose();this.boundsSlots=null;
            this.generationCommands?.Release();this.generationCommands=null;
            this.pool?.Dispose();this.pool=null;this.ready=null;
        }

        /// <summary>
        /// 破棄された camera の状態(cull の候補・描画記録・可視 index・引数の GPU buffer。slot が多いと 1 camera あたり数百 MB)を解放する。
        /// camera が破棄されても Dictionary のキーは残るので、解放しないと、この source が無効になるまで GPU の memory に残る(Scene View、撮影用、閉じた scene の camera)。
        /// </summary>
        private void ReleaseDestroyedCameras(){
            if(this.cameraStates.Count==0&&this.unsupported.Count==0){return;}
            this.destroyedCameras.Clear();
            foreach(Camera camera in this.cameraStates.Keys){if(camera==null){this.destroyedCameras.Add(camera);}}
            foreach(Camera camera in this.unsupported.Keys){if(camera==null&&!this.destroyedCameras.Contains(camera)){this.destroyedCameras.Add(camera);}}
            for(int i=0;i<this.destroyedCameras.Count;i++){
                Camera camera=this.destroyedCameras[i];
                if(this.cameraStates.TryGetValue(camera,out VirtualGeometryClusterCameraState state)){
                    state.Dispose();this.cameraStates.Remove(camera);
                }
                this.unsupported.Remove(camera);
                this.OnCameraReleased(camera);
            }
            this.destroyedCameras.Clear();
        }

        /// <summary>破棄された camera の状態を解放した後に呼ぶ。派生クラスが camera ごとに持つ値(選択の履歴など)を捨てる。既定では何もしない。</summary>
        protected virtual void OnCameraReleased(Camera camera){
        }

        private void OnBeginContextRendering(ScriptableRenderContext context,List<Camera> cameras){
            this.ReleaseDestroyedCameras();
            if(this.pool==null||this.pending.Count==0||Time.frameCount==this.lastGenerationFrame){return;}
            ComputeShader shader=VirtualGeometryClusterShaders.Cull;
            if(shader==null){this.lastError="VirtualGeometryClusterCull.computeが見つかりません。";return;}
            this.lastGenerationFrame=Time.frameCount;
            this.PrepareGenerationInputs(this.pending);
            int limit=Mathf.Min(this.generationBudget,this.boundsSlots.count);
            this.generating.Clear();
            // 入力の揃った slot を、要求の順に予算まで取る(揃っていない slot は順番を保って残す)。
            for(int i=0;i<this.pending.Count&&this.generating.Count<limit;i++){
                int slot=this.pending[i];
                if(!this.IsGenerationInputReady(slot)){continue;}
                this.generating.Add(slot);
            }
            if(this.generating.Count==0){return;}
            for(int i=0;i<this.generating.Count;i++){this.pendingSet.Remove(this.generating[i]);this.pending.Remove(this.generating[i]);}
            int count=this.generating.Count;
            CommandBuffer commands=this.generationCommands;commands.Clear();
            try{
                this.RecordGeneration(commands,this.pool.Vertices,this.generating);
            }catch(Exception error){
                this.lastError="cluster生成の記録に失敗しました: "+error.Message;Debug.LogException(error,this);
                return;
            }
            uint[] slots=new uint[count];
            for(int i=0;i<count;i++){slots[i]=(uint)this.generating[i];}
            commands.SetBufferData(this.boundsSlots,slots);
            int kernel=VirtualGeometryClusterShaders.BoundsKernel;
            VirtualGeometryGridLayout layout=this.pool.Layout;
            commands.SetComputeIntParam(shader,VirtualGeometryClusterShaders.SlotVertexCountId,layout.SlotVertexCount);
            commands.SetComputeIntParam(shader,VirtualGeometryClusterShaders.SlotClusterCountId,layout.SlotClusterCount);
            commands.SetComputeIntParam(shader,VirtualGeometryClusterShaders.BoundsSlotCountId,count);
            commands.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.PoolVerticesId,this.pool.Vertices);
            commands.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.TemplateRangesId,this.pool.TemplateRanges);
            commands.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.TemplateIndicesId,this.pool.TemplateIndices);
            commands.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.ClusterBoundsId,this.pool.ClusterBounds);
            commands.SetComputeBufferParam(shader,kernel,VirtualGeometryClusterShaders.BoundsSlotsId,this.boundsSlots);
            commands.DispatchCompute(shader,kernel,(count*layout.SlotClusterCount+63)/64,1,1);
            Graphics.ExecuteCommandBuffer(commands);
            // 同じqueueで後に描くので、この後のcameraの描画では生成済みとして扱える。
            for(int i=0;i<count;i++){this.ready[this.generating[i]]=true;}
            this.OnSlotsGenerated(this.generating);
        }

        /// <summary>
        /// slot の頂点と cluster の bounds を生成する GPU 処理を予約した直後に呼ぶ。GPU の処理はまだ終わっていない
        /// (この後の描画と readback は同じ queue で後に並ぶので、生成後の値を読む)。既定では何もしない。
        /// </summary>
        protected virtual void OnSlotsGenerated(IReadOnlyList<int> slots){
        }

        /// <summary>cluster の bounds(float4: 中心 xyz、半径 w。slot ごとに SlotClusterCount 個)。readback に使う。</summary>
        protected GraphicsBuffer ClusterBoundsBuffer{get{if(this.pool==null){return null;}return this.pool.ClusterBounds;}}

        internal VirtualGeometryClusterPool Pool=>this.pool;

        internal void SetCameraSupport(Camera camera,string reason){
            if(camera==null){return;}
            if(reason==null){this.unsupported.Remove(camera);}else{this.unsupported[camera]=reason;}
        }

        internal bool CanDraw(Camera camera){
            return this.pool!=null&&camera!=null&&!this.unsupported.ContainsKey(camera);
        }

        internal bool TryGetExistingCameraState(Camera camera,out VirtualGeometryClusterCameraState state){
            state=null;
            return camera!=null&&this.cameraStates.TryGetValue(camera,out state);
        }

        internal VirtualGeometryClusterCameraState GetCameraState(Camera camera){
            if(!this.cameraStates.TryGetValue(camera,out VirtualGeometryClusterCameraState state)){
                state=new VirtualGeometryClusterCameraState(this.pool.Layout,this.MaximumDrawSlots);
                this.cameraStates.Add(camera,state);
            }
            return state;
        }

        /// <summary>
        /// RenderFeatureがcameraごとに呼ぶ。描く ready slot を (slot, draw) の候補へ写し、draw ごとの出力先を決める。
        /// slot の合計は最大 MaximumDrawSlots。ready の slot が無い draw は捨てる。候補の数を返す。
        /// </summary>
        internal int CollectCandidates(in VirtualGeometryClusterView view,VirtualGeometryClusterCameraState state){
            VirtualGeometryClusterDraws draws=state.Draws;
            draws.Reset(new VirtualGeometryClusterCullSpace(view.CameraPosition,view.FrustumPlanes,view.ViewProjection,view.NearPlane,true));
            this.SelectDraws(in view,draws);
            int capacity=state.RecordData.Length;
            int slotIndexCount=this.pool.Layout.SlotIndexCount;
            int candidates=0;int drawCount=0;int skipped=0;
            int[] compact=new int[draws.DrawCount];
            for(int d=0;d<compact.Length;d++){compact[d]=-1;}
            for(int i=0;i<draws.Slots.Count;i++){
                int slot=draws.Slots[i];
                if(!this.IsReady(slot)){continue;}
                if(candidates>=capacity){skipped++;continue;}
                int source=draws.SlotDraw[i];
                int target=compact[source];
                if(target<0){
                    target=drawCount++;compact[source]=target;
                    Matrix4x4 cull=draws.ObjectToCull[source];
                    state.RecordData[target]=new VirtualGeometryClusterDrawRecord{
                        Row0=cull.GetRow(0),Row1=cull.GetRow(1),Row2=cull.GetRow(2),OutputStart=0,Scale=MaximumScale(cull),
                    };
                    state.DrawObjectToWorld[target]=draws.ObjectToWorld[source];
                    state.DrawProperties[target]=draws.Properties[source];
                }
                state.CandidateData[candidates*2]=(uint)slot;state.CandidateData[candidates*2+1]=(uint)target;
                candidates++;
            }
            // draw ごとの出力先は、その draw の候補の数×slot の index 数の区間(合計は容量以内)。
            var counts=new int[drawCount];
            for(int i=0;i<candidates;i++){counts[state.CandidateData[i*2+1]]++;}
            uint start=0;
            for(int d=0;d<drawCount;d++){
                state.RecordData[d].OutputStart=start;
                start+=(uint)(counts[d]*slotIndexCount);
            }
            if(skipped>0){this.lastError="描くslotが上限("+capacity+")を超え、"+skipped+"個を描けませんでした。";}
            state.CandidateCount=candidates;state.DrawCount=drawCount;state.CullSpace=draws.CullSpace;
            Plane[] planes=draws.CullSpace.Planes;
            for(int i=0;i<6;i++){state.PlaneData[i]=new Vector4(planes[i].normal.x,planes[i].normal.y,planes[i].normal.z,planes[i].distance);}
            return candidates;
        }

        private static float MaximumScale(Matrix4x4 matrix){
            float x=new Vector3(matrix.m00,matrix.m10,matrix.m20).magnitude;
            float y=new Vector3(matrix.m01,matrix.m11,matrix.m21).magnitude;
            float z=new Vector3(matrix.m02,matrix.m12,matrix.m22).magnitude;
            return Mathf.Max(x,Mathf.Max(y,z));
        }

        /// <summary>検証用。slot の頂点(配置は Layout)を同期 readback で返す。</summary>
        public VirtualGeometryPackedVertex[] ReadbackSlotVerticesForDiagnostics(int slot){
            int count=this.pool.Layout.SlotVertexCount;
            var result=new VirtualGeometryPackedVertex[count];
            this.pool.Vertices.GetData(result,0,slot*count,count);
            return result;
        }

        /// <summary>検証用。直近のcullの統計(候補cluster、Frustum棄却、HZB棄却、可視)を同期readbackで返す。</summary>
        public uint[] ReadbackStatisticsForDiagnostics(Camera camera){
            uint[] result=new uint[4];
            if(camera!=null&&this.cameraStates.TryGetValue(camera,out VirtualGeometryClusterCameraState state)){state.Statistics.GetData(result);}
            return result;
        }

        /// <summary>検証用。cull の統計と indirect args の合計を非同期 readback で返す（同期 GetData が使えない WebGPU 用）。
        /// done の配列は [0..3]=統計(候補,Frustum棄却,HZB棄却,可視)、[4]=全 draw の index 数の合計、[5]=draw 数。失敗は null。</summary>
        public void RequestCullReadbackForDiagnostics(Camera camera,Action<uint[]> done){
            if(camera==null||!this.cameraStates.TryGetValue(camera,out VirtualGeometryClusterCameraState state)||state.DrawCount<=0){done(null);return;}
            int drawCount=state.DrawCount;
            AsyncGPUReadback.Request(state.Statistics,statistics=>{
                if(statistics.hasError){done(null);return;}
                uint[] stats=statistics.GetData<uint>().ToArray();
                AsyncGPUReadback.Request(state.Arguments,arguments=>{
                    if(arguments.hasError){done(null);return;}
                    uint[] args=arguments.GetData<uint>().ToArray();
                    var result=new uint[6];
                    for(int i=0;i<4&&i<stats.Length;i++){result[i]=stats[i];}
                    for(int d=0;d<drawCount&&d*4<args.Length;d++){result[4]+=args[d*4];}
                    result[5]=(uint)drawCount;
                    done(result);
                });
            });
        }

        /// <summary>検証用。直近の描画の indirect args を同期 readback し、全 draw の index 数の合計を [0] に、draw 数を [1] に返す。</summary>
        public uint[] ReadbackArgumentsForDiagnostics(Camera camera){
            uint[] result=new uint[4];
            if(camera!=null&&this.cameraStates.TryGetValue(camera,out VirtualGeometryClusterCameraState state)&&state.DrawCount>0){
                var arguments=new uint[state.DrawCount*4];
                state.Arguments.GetData(arguments,0,0,arguments.Length);
                for(int d=0;d<state.DrawCount;d++){result[0]+=arguments[d*4];}
                result[1]=(uint)state.DrawCount;
            }
            return result;
        }
    }
}
