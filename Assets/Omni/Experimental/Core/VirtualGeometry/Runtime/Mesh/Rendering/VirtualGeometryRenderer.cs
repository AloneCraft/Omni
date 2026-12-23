using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualizedGeometry{
    /// <summary>
    /// 通常のMeshFilter/MeshRendererとVirtual Geometryの描画をつなぐ非表示の部品。モデルのインポートで自動で付き、Inspectorには表示しない。
    /// MeshFilterには低密度の代替Mesh(UE5のFallback Mesh相当)が入り、影・当たり判定・カリング・VGが使えないときの表示を受け持つ。
    /// </summary>
    [ExecuteAlways,DisallowMultipleComponent,RequireComponent(typeof(MeshFilter),typeof(MeshRenderer)),AddComponentMenu("")]
    public sealed partial class VirtualGeometryRenderer:MonoBehaviour,IVirtualGeometryDrawable{
        [SerializeField,Tooltip("変換済みの仮想ジオメトリ。モデルのInspectorで「Virtual Geometry」にチェックを入れるとモデル内に作られます。")] private VirtualGeometryMeshAsset meshAsset;
        [SerializeField,Min(0),Tooltip("許容する画面上の誤差(pixel)。大きいほど早く粗いLOD段へ切り替わり、描画三角形が減ります。")] private float lodErrorThresholdPixels=2;
        [SerializeField,Range(0,0.95f),Tooltip("細かい段と粗い段の切替閾値に持たせる余裕の割合。0.1で±10%。境界付近での往復を防ぎます。")] private float lodHysteresis=0.1f;
        [SerializeField] private VirtualGeometryDebugView debugView;
        public VirtualGeometryDebugView DebugView=>this.debugView;
        [SerializeField] private bool virtualShadows=true;
        /// <summary>主光源(Directional)の影を、Proxyではなく VG 自身の cluster で落とす。切ると Proxy の影に戻る。追加光源(Spot、Point)の影は VG では落とさない。</summary>
        public bool UseVirtualShadows{get=>this.virtualShadows;set=>this.virtualShadows=value;}
        /// <summary>今の camera で VG が影を落とす(RenderFeature が決める)。true の間は Proxy の影を止める。</summary>
        internal bool VirtualShadowActive;
        public bool VirtualShadowActiveForDiagnostics=>this.VirtualShadowActive;
        public void SetDebugView(VirtualGeometryDebugView view){this.debugView=view;}
        [SerializeField] private bool enableFrustumCulling=true;
        [SerializeField] private bool enableOcclusionCulling=true;
        public bool EnableFrustumCulling=>this.enableFrustumCulling;
        public bool EnableOcclusionCulling=>this.enableOcclusionCulling;

        /// <summary>M3検証と比較表示でカリングを個別に切り替える。</summary>
        public void SetCullingSettings(bool frustum,bool occlusion){
            this.enableFrustumCulling=frustum;this.enableOcclusionCulling=occlusion;
        }

        [SerializeField,Tooltip("Streaming: 必要なpageだけ読み込みます。AllResident: 全geometryを常駐させます(比較用)。")] private VirtualGeometryStreamingMode streamingMode=VirtualGeometryStreamingMode.Streaming;
        [SerializeField] private VirtualGeometryStreamingSettings streamingSettings=new VirtualGeometryStreamingSettings();
        public VirtualGeometryStreamingStatistics StreamingStatistics=>this.gpuPage?.StreamingController?.Statistics;
        public long DiagnosticGeometryAllocatedBytes{
            get{if(this.gpuPage==null){return 0;}return (long)this.gpuPage.VertexBuffer.count*this.gpuPage.VertexBuffer.stride+(long)this.gpuPage.IndexBuffer.count*this.gpuPage.IndexBuffer.stride;}
        }
        public bool IsStreamingRootReady=>this.gpuPage!=null&&(this.gpuPage.StreamingController==null||this.gpuPage.StreamingController.RootReady);
        public void SetStreamingConfiguration(VirtualGeometryStreamingMode mode,VirtualGeometryStreamingSettings settings){
            this.streamingMode=mode;this.streamingSettings=settings.Clone();this.Reload();
        }
        public void RetryStreamingFailures(){this.gpuPage?.StreamingController?.RetryFailures();}
        private VirtualGeometryGpuPage gpuPage;
        private VirtualGeometryReferenceCache<VirtualGeometryGpuPage>.Lease resourceLease;
        /// <summary>直近に描いた camera の batch(page × camera で、同じ page を描く instance が共有する)。診断の読み戻しで slot を引く。</summary>
        internal VirtualGeometrySelectionBatch LastBatch;
        public string SharedResourceKey=>this.meshAsset==null?string.Empty:VirtualGeometryGpuResourceCache.Key(this.meshAsset,this.streamingMode,this.streamingSettings);
        public static int SharedResourceCount=>VirtualGeometryGpuResourceCache.Count;
        public long DiagnosticMetadataAllocatedBytes=>this.gpuPage?.MetadataAllocatedBytes??0;
        /// <summary>明示的な診断用同期readback。通常の描画/streamingからは呼ばない。</summary>
        public VirtualGeometryInstanceMetrics ReadMetricsForDiagnostics(Camera camera=null){
            var result=new VirtualGeometryInstanceMetrics{GeometryKey=this.meshAsset?.ContentHash,ResourceKey=this.SharedResourceKey,InputTriangles=this.meshAsset?.InputTriangleCount??0,UniqueTriangles=this.meshAsset?.LeafTriangleCount??0,
                GpuGeometryBytes=this.DiagnosticGeometryAllocatedBytes,GpuMetadataBytes=this.DiagnosticMetadataAllocatedBytes,GpuSelectionBytes=this.DiagnosticSelectionAllocatedBytes,CpuCacheBytes=this.StreamingStatistics?.CpuBytes??0};
            VirtualGeometrySelectionBatch batch=camera==null?this.LastBatch:this.gpuPage?.FindBatch(camera,false);
            if(batch!=null&&!batch.Disposed&&batch.TryGetSlot(this,out int slot)&&!this.IsFallbackVisible){
                var snapshot=batch.Readback(slot,false);result.SelectedClusters=snapshot.CullingStatistics[0];result.VisibleClusters=snapshot.CullingStatistics[3];
                for(int i=0;i<snapshot.Arguments.Length;i+=4){result.DrawnTriangles+=snapshot.Arguments[i]/3;if(snapshot.Arguments[i]>0){result.DrawCalls++;}}
            }
            else if(!this.IsFallbackVisible&&this.gpuPage?.ArgumentsBuffer!=null){
                var arguments=new uint[this.gpuPage.ArgumentsBuffer.count];this.gpuPage.ArgumentsBuffer.GetData(arguments);
                result.SelectedClusters=(uint)this.gpuPage.ClusterBuffer.count;result.VisibleClusters=result.SelectedClusters;
                for(int i=0;i<arguments.Length;i+=4){result.DrawnTriangles+=arguments[i]/3;if(arguments[i]>0){result.DrawCalls++;}}
            }
            else if(this.IsFallbackVisible&&this.meshAsset!=null){result.DrawnTriangles=this.meshAsset.ProxyTriangleCount;result.DrawCalls=this.meshAsset.MaterialCount;}
            return result;
        }
        public long DiagnosticSelectionAllocatedBytes=>this.gpuPage?.BatchBytes??0;
        private string lastError;
        private bool reloadPending;

        public VirtualGeometryMeshAsset MeshAsset=>this.meshAsset;
        public float LodErrorThresholdPixels=>this.lodErrorThresholdPixels;
        public float LodHysteresis=>this.lodHysteresis;
        public Bounds WorldBounds{
            get{
                if(this.meshAsset==null){return new Bounds(this.transform.position,Vector3.zero);}
                return this.BoundsIn(this.transform.localToWorldMatrix);
            }
        }

        public void RefreshAsset(){if(this.isActiveAndEnabled){this.Reload();}}
        public void SetMeshAsset(VirtualGeometryMeshAsset asset){
            if(this.meshAsset==asset&&this.gpuPage!=null){return;}
            VirtualGeometryMeshAsset previous=this.meshAsset;
            this.meshAsset=asset;
            // 代替Meshを通常MeshFilterへ入れ、影・当たり判定・カリング・代替表示を通常の仕組みで行う。
            MeshFilter filter=this.GetComponent<MeshFilter>();
            if(filter!=null&&asset!=null&&filter.sharedMesh!=asset.ProxyMesh){filter.sharedMesh=asset.ProxyMesh;}
            // 変換データを外したときに、前の代替Meshが通常のMeshとして残って見え続けないようにする。利用者が入れたMeshは触らない。
            if(filter!=null&&asset==null&&previous!=null&&filter.sharedMesh==previous.ProxyMesh){filter.sharedMesh=null;}
            this.EnsureMaterialSlots();this.Reload();
        }

        public void SetLodSettings(float errorThresholdPixels,float hysteresis){
            if(!float.IsFinite(errorThresholdPixels)||errorThresholdPixels<0){throw new ArgumentOutOfRangeException(nameof(errorThresholdPixels));}
            if(!float.IsFinite(hysteresis)||hysteresis<0||hysteresis>=1){throw new ArgumentOutOfRangeException(nameof(hysteresis));}
            this.lodErrorThresholdPixels=errorThresholdPixels;this.lodHysteresis=hysteresis;
        }


        /// <summary>主光源の影の選択状態を同期読み戻しする(診断用。最後に描いた cascade の結果)。</summary>
        public VirtualGeometryGpuSelectionSnapshot ReadbackShadowSelectionForDiagnostics(Camera camera){
            VirtualGeometrySelectionBatch batch=camera==null?null:this.gpuPage?.FindBatch(camera,true);
            if(batch==null||!batch.TryGetSlot(this,out int slot)){return null;}
            return batch.Readback(slot);
        }

        public VirtualGeometryGpuSelectionSnapshot ReadbackSelectionForDiagnostics(){
            if(this.gpuPage==null){throw new InvalidOperationException("Virtual Geometry page is not loaded.");}
            if(this.LastBatch==null||!this.LastBatch.TryGetSlot(this,out int slot)){throw new InvalidOperationException("No camera has selected this instance yet.");}
            return this.LastBatch.Readback(slot);
        }

        public VirtualGeometryGpuSelectionSnapshot ReadbackSelectionForDiagnostics(Camera camera){
            VirtualGeometrySelectionBatch batch=this.gpuPage?.FindBatch(camera,false);
            if(batch==null||!batch.TryGetSlot(this,out int slot)){throw new InvalidOperationException("This camera has no selection state.");}
            return batch.Readback(slot);
        }
        /// <summary>node indexごとの階層Level。0が最詳細leaf。</summary>
        internal uint[] NodeLevels=>this.gpuPage?.NodeLevels;
        public Vector4[] ReadDebugVerticesForDiagnostics(Camera camera){VirtualGeometrySelectionBatch batch=this.gpuPage?.FindBatch(camera,false);if(batch==null){throw new InvalidOperationException("Camera has not rendered.");}var values=new Vector4[batch.DebugBuffer.count];batch.DebugBuffer.GetData(values);return values;}
        /// <summary>この camera の batch の中の slot(診断用)。無ければ -1。</summary>
        public int DiagnosticSlot(Camera camera){VirtualGeometrySelectionBatch batch=this.gpuPage?.FindBatch(camera,false);return batch!=null&&batch.TryGetSlot(this,out int slot)?slot:-1;}
        /// <summary>この page を camera で描く全 instance の、描いた三角形の合計と、描いた instance の数(診断用。1 回の読み戻し)。</summary>
        public void DiagnosticBatchTotals(Camera camera,out int drawnInstances,out long drawnTriangles){
            drawnInstances=0;drawnTriangles=0;
            VirtualGeometrySelectionBatch batch=this.gpuPage?.FindBatch(camera,false);if(batch==null){return;}
            batch.ReadbackTotals(out uint[] arguments,out uint[] _);
            int materials=this.gpuPage.MaterialCount;int rows=batch.RowCount;
            for(int slot=0;slot<batch.Capacity;slot++){
                long count=0;
                for(int m=0;m<materials;m++){count+=arguments[(slot*materials+m)*4]+arguments[(rows+slot*materials+m)*4];}
                if(count>0){drawnInstances++;drawnTriangles+=count/3;}
            }
        }
        /// <summary>直近の描画の統計(考慮・Frustum棄却・HZB棄却・可視)を非同期に取る。WebGPU でも使える(Player の受入の確認用)。</summary>
        public void DiagnosticRequestStatistics(Camera camera,Action<uint[]> completed){
            VirtualGeometrySelectionBatch batch=this.gpuPage?.FindBatch(camera,false);
            if(batch==null||!batch.TryGetSlot(this,out int slot)){completed(null);return;}
            batch.RequestStatistics(slot,completed);
        }
        /// <summary>直近の描画の引数の行(1 パス目、2 パス目の順に、material ごとの 4 つ)を非同期に取る(Player の受入の確認用)。</summary>
        public void DiagnosticRequestArguments(Camera camera,Action<uint[]> completed){
            VirtualGeometrySelectionBatch batch=this.gpuPage?.FindBatch(camera,false);
            if(batch==null||!batch.TryGetSlot(this,out int slot)){completed(null);return;}
            batch.RequestArguments(slot,completed);
        }
        public int DiagnosticCameraStateCount=>this.gpuPage?.MainBatchCount??0;
        public bool SharesStreamingResourceWith(VirtualGeometryRenderer other)=>other!=null&&this.gpuPage!=null&&ReferenceEquals(this.gpuPage,other.gpuPage);

        private static readonly Unity.Profiling.ProfilerMarker TryGetPageMarker=new Unity.Profiling.ProfilerMarker("VG.TryGetGpuPage");
        internal bool TryGetGpuPage(out VirtualGeometryGpuPage page){
            using(TryGetPageMarker.Auto()){return this.TryGetGpuPageCore(out page);}
        }
        private bool TryGetGpuPageCore(out VirtualGeometryGpuPage page){
            if(this.webLoad!=null){this.CompleteWebLoad();}
            if(this.isActiveAndEnabled&&this.webLoad==null&&((this.gpuPage==null&&this.lastError==null)||(this.resourceLease!=null&&!this.resourceLease.IsValid))){this.Reload();}
            this.gpuPage?.TickStreaming(Time.frameCount);page=this.gpuPage;return page!=null;
        }

        internal float MaximumWorldScale=>VirtualGeometryScreenSize.MaximumScale(this.transform.localToWorldMatrix);

        private void OnDrawGizmos(){if(this.debugView==VirtualGeometryDebugView.Loading||this.debugView==VirtualGeometryDebugView.Culling){Gizmos.color=this.IsStreamingRootReady?Color.green:Color.yellow;Bounds bounds=this.WorldBounds;Gizmos.DrawWireCube(bounds.center,bounds.size);}}
        private static readonly Unity.Profiling.ProfilerMarker UpdateMarker=new Unity.Profiling.ProfilerMarker("VG.Update");
        private void Update(){
            using(UpdateMarker.Auto()){this.UpdateCore();}
        }
        private void UpdateCore(){
            if(this.reloadPending){this.ApplySerializedChanges();}
            this.gpuPage?.TickStreaming(Time.frameCount);
            this.gpuPage?.PruneBatches();
            List<Camera> expiredDecisions=null;foreach(var pair in this.cameraDecisions){if(pair.Key==null){expiredDecisions??=new List<Camera>();expiredDecisions.Add(pair.Key);}}
            if(expiredDecisions!=null){foreach(Camera camera in expiredDecisions){this.cameraDecisions.Remove(camera);}}
            this.ReleaseDestroyedPlacementCameras();
        }
        /// <summary>Domain Reload前と検証の再初期化で、instance/camera資源を先に解放する。</summary>
        public static void ReleaseResourcesForReload(){
            foreach(var renderer in VirtualGeometryRenderRegistry.Renderers){if(renderer!=null){renderer.Release();}}
            VirtualGeometryGpuResourceCache.Reset();VirtualGeometryDiagnostics.Reset();
        }
        // インポート中のモデルやPrefab assetのGameObjectはsceneに属さない。そこではGPU資源・Proxy・camera購読を作らない。
        private bool InScene=>this.gameObject.scene.IsValid();
        // 部品は利用者が触るものではないため、追加された時点でInspectorから隠す。
        private void Reset(){this.hideFlags|=HideFlags.HideInInspector;}
        private void Awake(){this.hideFlags|=HideFlags.HideInInspector;}
        private void OnEnable(){
            if(!this.InScene){return;}
            VirtualGeometryRenderRegistry.Add(this);RenderPipelineManager.beginCameraRendering+=this.BeforeCamera;this.Reload();
        }
        private void OnDisable(){RenderPipelineManager.beginCameraRendering-=this.BeforeCamera;VirtualGeometryRenderRegistry.Remove(this);this.Release();this.DestroyProxy();}

        // OnValidate中のGameObject破棄/生成は禁止されるため、安全なUpdateで再構築する。
        private void OnValidate(){
            this.lodErrorThresholdPixels=Mathf.Max(0,this.lodErrorThresholdPixels);
            this.lodHysteresis=Mathf.Clamp(this.lodHysteresis,0,0.95f);
            this.hideFlags|=HideFlags.HideInInspector;
            this.reloadPending=true;
        }

        /// <summary>
        /// Inspector等のserialized変更を反映する。LOD閾値等の変更だけなら影専用の子のMaterialと有効状態を更新する。
        /// Mesh Assetやstreaming設定が変わったときだけGPU資源とProxyを作り直す。毎回作り直すと、slider操作のたびにProxy表示へ戻り読込もやり直しになる。
        /// </summary>
        private void ApplySerializedChanges(){
            this.reloadPending=false;
            bool loaded=this.gpuPage!=null||this.lastError!=null;
            if(this.isActiveAndEnabled&&loaded&&this.shadowRoot!=null&&this.meshAsset==this.loadedAsset&&this.SharedResourceKey==this.loadedKey){
                this.UpdateShadowCaster();
                return;
            }
            this.Reload();
        }

        private VirtualGeometryMeshAsset loadedAsset;private string loadedKey;

        private void Reload(){
            this.reloadPending=false;this.InvalidateMaterialCache();
            this.Release();this.lastError=null;this.loadedAsset=null;this.loadedKey=null;
            if(!this.isActiveAndEnabled||!this.InScene){this.DestroyProxy();return;}this.CreateProxy();
            if(this.meshAsset==null){return;}
            this.loadedAsset=this.meshAsset;this.loadedKey=this.SharedResourceKey;
            // WebGL は File を使えないので、HTTP の Range で archive を読む(非同期。終わるまでは Proxy を表示する)。
            if(Application.platform==RuntimePlatform.WebGLPlayer){this.BeginWebLoad();return;}
            try{
                this.resourceLease=VirtualGeometryGpuResourceCache.Acquire(this.meshAsset,this.streamingMode,this.streamingSettings);
                this.gpuPage=this.resourceLease.Value;this.gpuPage.SupportsIndependentRefinement=this.meshAsset.BuilderVersion>=VirtualGeometryMeshAsset.IndependentCutBuilderVersion;this.lastError=null;
            }catch(Exception error){
                this.lastError=error.Message;
                // 読込拒否はInspector/VG Statsへ表示し、生成済みProxyへ退避する。
            }
        }

        private System.Threading.Tasks.Task<VirtualGeometryWebArchive> webLoad;
        private void BeginWebLoad(){
            string url=Application.streamingAssetsPath.TrimEnd('/')+"/"+this.meshAsset.PageRelativePath;
            this.webLoad=VirtualGeometryWebArchive.OpenAsync(url);
        }
        // WebGL の読み込みが終わったら、main thread で GPU 資源を作る(失敗は Proxy に退避して理由を残す)。
        private void CompleteWebLoad(){
            var task=this.webLoad;if(task==null||!task.IsCompleted){return;}
            this.webLoad=null;
            if(task.IsFaulted||task.IsCanceled){this.lastError=(task.Exception?.GetBaseException().Message)??"読み込みが取り消されました。";return;}
            try{
                VirtualGeometryWebArchive archive=task.Result;VirtualGeometryStreamingSettings settings=this.streamingSettings;
                this.resourceLease=VirtualGeometryGpuResourceCache.Acquire(this.meshAsset,this.streamingMode,settings,()=>VirtualGeometryGpuPage.LoadStreaming(archive,settings));
                this.gpuPage=this.resourceLease.Value;this.gpuPage.SupportsIndependentRefinement=this.meshAsset.BuilderVersion>=VirtualGeometryMeshAsset.IndependentCutBuilderVersion;this.lastError=null;
            }catch(Exception error){this.lastError=error.Message;}
        }

        private void Release(){
            this.webLoad=null;
            this.gpuPage?.ReleaseInstance(this);this.LastBatch=null;
            this.placementProperties.Clear();
            this.resourceLease?.Dispose();this.resourceLease=null;this.gpuPage=null;
        }
    }

    public sealed class VirtualGeometryGpuSelectionSnapshot{
        public uint[] SelectionFlags{get;}
        public uint[] Arguments{get;}
        public uint[] VisibleIndices{get;}
        /// <summary>直近の描画で考慮した数、Frustum棄却数、HZB棄却数、可視数の順。</summary>
        public uint[] CullingStatistics{get;}

        internal VirtualGeometryGpuSelectionSnapshot(uint[] selectionFlags,uint[] arguments,uint[] visibleIndices,uint[] cullingStatistics){
            this.SelectionFlags=selectionFlags;this.Arguments=arguments;this.VisibleIndices=visibleIndices;this.CullingStatistics=cullingStatistics;
        }
    }

    internal static class VirtualGeometryRenderRegistry{
        private static readonly List<VirtualGeometryRenderer> renderers=new List<VirtualGeometryRenderer>();
        public static IReadOnlyList<VirtualGeometryRenderer> Renderers=>renderers;
        public static void Add(VirtualGeometryRenderer renderer){if(renderer!=null&&!renderers.Contains(renderer)){renderers.Add(renderer);}}
        public static void Remove(VirtualGeometryRenderer renderer){renderers.Remove(renderer);}
    }

    internal sealed partial class VirtualGeometryGpuPage:IDisposable{
        /// <summary>頂点(<see cref="VirtualGeometryCompressedVertex"/>、16 または 20 byte を 1 word ずつの配列で)。位置は VertexMinimum・VertexExtent の範囲の中で量子化している。</summary>
        public GraphicsBuffer VertexBuffer{get;private set;}
        /// <summary>頂点が圧縮形式(20 B)か。外から渡した動的な pool(<see cref="LoadDynamic"/>)は、そのまま(32 B)。</summary>
        public bool VerticesCompressed{get;private set;}=true;
        // 外から渡された頂点 buffer と動的な cluster の bounds は、この page が解放しない。
        private bool ownsVertexBuffer=true;
        private static GraphicsBuffer dummyDynamicBounds;
        /// <summary>動的な cluster の bounds の表(Cell ごとに <see cref="DynamicClusterCount"/> 個の float4: 中心 xyz、半径 w)。静的な page は null。</summary>
        public GraphicsBuffer DynamicBoundsBuffer{get;private set;}
        /// <summary>1 Cell の動的な cluster の数。0 なら page の静的な bounds を使う。</summary>
        public int DynamicClusterCount{get;private set;}
        public GraphicsBuffer DynamicBoundsOrDummy{
            get{
                if(this.DynamicBoundsBuffer!=null){return this.DynamicBoundsBuffer;}
                if(dummyDynamicBounds==null){
                    // 全 page と camera で共有する。個々の描画の終了時には解放しない。
                    dummyDynamicBounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,16);
#if UNITY_EDITOR
                    UnityEditor.AssemblyReloadEvents.beforeAssemblyReload+=ResetDummies;
                    UnityEditor.EditorApplication.quitting+=ResetDummies;
#else
                    Application.quitting+=ResetDummies;
#endif
                }
                return dummyDynamicBounds;
            }
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetDummies(){
            if(dummyDynamicBounds==null){return;}
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload-=ResetDummies;
            UnityEditor.EditorApplication.quitting-=ResetDummies;
#else
            Application.quitting-=ResetDummies;
#endif
            dummyDynamicBounds.Dispose();dummyDynamicBounds=null;
        }
        /// <summary>UV を 16 bit ずつに詰めた頂点(16 byte)か、float のまま(20 byte)か。buffer は 1 word ずつの配列で、1 頂点が <see cref="VertexWords"/> word。</summary>
        public bool VertexUvPacked{get;private set;}
        public int VertexWords=>VirtualGeometryVertexCompression.VertexWords(this.VertexUvPacked);
        /// <summary>
        /// true なら、<see cref="VertexBuffer"/> は streaming archive(版 6)の page を符号化したまま置いた pool で、<see cref="IndexBuffer"/> も同じ buffer(頂点も index も、符号化した page の中にある)。
        /// 頂点の shader と index を作る compute が、page の bit 列から直接読む。
        /// </summary>
        public bool PackedPool{get;private set;}
        /// <summary>詰めた UV の範囲(最小と幅)。float のままなら幅 0。</summary>
        public Vector2 UvMinimum{get;private set;}
        public float UvExtent{get;private set;}
        /// <summary>shader へ渡す UV の範囲(x・y = 最小、z = 幅、w = 詰めているなら 1)。</summary>
        public Vector4 VertexUv=>new Vector4(this.UvMinimum.x,this.UvMinimum.y,this.UvExtent,this.VertexUvPacked?1f:0f);
        /// <summary>packed の pool の UV の範囲。page の UV を格子で持つかは archive の UV の範囲だけで決まる(診断用の固定の影響を受けない)。</summary>
        private void SetPackedUvRange(Vector2 minimum,float extent){
            this.VertexUvPacked=VirtualGeometryVertexCompression.IsPackableExtent(extent);
            this.UvMinimum=this.VertexUvPacked?minimum:Vector2.zero;this.UvExtent=this.VertexUvPacked?extent:0f;
        }
        private void SetUvRange(Vector2 minimum,float extent){
            this.VertexUvPacked=VirtualGeometryVertexCompression.CanPackUv(extent);
            this.UvMinimum=this.VertexUvPacked?minimum:Vector2.zero;this.UvExtent=this.VertexUvPacked?extent:0f;
        }
        public Vector3 VertexMinimum{get;private set;}
        public Vector3 VertexExtent{get;private set;}
        private void SetVertexRange(Bounds bounds){
            VirtualGeometryVertexCompression.GetPositionRange(bounds,out Vector3 minimum,out Vector3 extent);
            this.VertexMinimum=minimum;this.VertexExtent=extent;
        }
        public GraphicsBuffer IndexBuffer{get;private set;}
        public GraphicsBuffer ClusterBuffer{get;private set;}public GraphicsBuffer LegacyDebugBuffer{get;private set;}
        public GraphicsBuffer NodeBuffer{get;private set;}
        /// <summary>各groupの入力を出力しているgroupのindex(nodeの FirstChild、ChildCount の範囲)。</summary>
        public GraphicsBuffer GroupLinkBuffer{get;private set;}
        /// <summary>groupの段の最大値。階層選択は、この段から0へ1段ずつ細分化の可否を決める。</summary>
        public int MaximumLevel{get;private set;}
        /// <summary>groupのindexを段の昇順に並べたbuffer(階層選択が段ごとの範囲を処理する)と、各段の先頭の位置。</summary>
        public GraphicsBuffer LevelNodeBuffer{get;private set;}
        /// <summary>段 1 以上の group を <see cref="VirtualGeometryHierarchy.ChunkSize"/> 個ずつにまとめた chunk の表(境界の球と誤差の最大。<see cref="VirtualGeometryHierarchy.BuildGroupChunks"/>)。</summary>
        public GraphicsBuffer ChunkBuffer{get;private set;}
        public int[] LevelStarts{get;private set;}
        /// <summary>LevelStarts と同じ値の buffer(最粗の段を 1 つの thread group で続けて処理する kernel が読む)。</summary>
        public GraphicsBuffer LevelStartBuffer{get;private set;}
        /// <summary>この段より粗い段(MaximumLevel まで)は、どれも group が <see cref="TopLevelThreads"/> 以下。1 以上。該当が無ければ MaximumLevel+1。</summary>
        public int TopMinimumLevel{get;private set;}
        public const int TopLevelThreads=256;
        public GraphicsBuffer MaterialRangeBuffer{get;private set;}
        public GraphicsBuffer PageResidencyBuffer{get;private set;}
        // PageResidencyBuffer は PageCount 個の常駐の印の後ろに、NodeCount 個の「group が細分化しても整合する」印(独立な判定が使う)を持つ(buffer の束縛を増やさないため)。
        /// <summary>階層を持たない page の、固定の描画引数(階層を持つ page の引数は batch が持つ)。</summary>
        public GraphicsBuffer ArgumentsBuffer{get;private set;}
        public int MaterialCount{get;private set;}
        public int NodeCount{get;private set;}
        public int PageCount{get;private set;}
        /// <summary>全 leaf の index の数(1 instance が全部細かく描かれたときの可視 index の数)。</summary>
        public int VisibleIndexCapacity{get;private set;}
        /// <summary>
        /// この page を描く batch が持つ、共有の可視 index buffer の容量(index の数)。既定は <see cref="VirtualGeometrySelectionBatch.IndexBudget"/>。
        /// 描く Cell の数 × <see cref="VisibleIndexCapacity"/> がこれを超えると、超えた cluster は描かれず穴になる(階層選択の AssignOutputs が捨てる)。
        /// 描く数を決める供給元(<see cref="VirtualGeometry.World.PlanetCellDrawBudget"/>)が、選択の上限に合わせて <see cref="RequireVisibleIndexBudget"/> で広げる。
        /// </summary>
        public int VisibleIndexBudget{get;private set;}=VirtualGeometrySelectionBatch.IndexBudget;
        private readonly Dictionary<object,int> visibleIndexRequests=new Dictionary<object,int>();
        /// <summary>
        /// owner が描く Cell に要る可視 index の数を伝える。page を共有する供給元(平面)は同じ batch に描くので、容量は全員の要求の合計(既定の容量以上、機器の上限以下)になる。
        /// 容量は広がるだけで、縮めない(batch の buffer は作り直さない)。
        /// </summary>
        public void RequireVisibleIndexBudget(object owner,int indices,int limit){
            this.visibleIndexRequests[owner]=Math.Max(0,indices);
            long sum=0;
            foreach(int request in this.visibleIndexRequests.Values){sum+=request;}
            int wanted=(int)Math.Min(Math.Max(sum,VirtualGeometrySelectionBatch.IndexBudget),Math.Max(limit,VirtualGeometrySelectionBatch.IndexBudget));
            if(wanted>this.VisibleIndexBudget){this.VisibleIndexBudget=wanted;}
        }
        /// <summary>owner の要求を外す(容量は縮めない)。</summary>
        public void ReleaseVisibleIndexBudget(object owner){
            this.visibleIndexRequests.Remove(owner);
        }
        public uint[] NodeLevels{get;private set;}
        public bool HasHierarchy=>this.NodeCount>0;
        public long MetadataAllocatedBytes=>BufferBytes(this.ClusterBuffer)+BufferBytes(this.NodeBuffer)+BufferBytes(this.MaterialRangeBuffer)+BufferBytes(this.PageResidencyBuffer)+BufferBytes(this.PageTableBuffer)+BufferBytes(this.LegacyDebugBuffer);
        private static long BufferBytes(GraphicsBuffer buffer)=>buffer!=null?(long)buffer.count*buffer.stride:0;

        public static VirtualGeometryGpuPage Load(VirtualGeometryMeshAsset asset,VirtualGeometryStreamingMode mode,VirtualGeometryStreamingSettings settings){
            if(asset==null){throw new ArgumentNullException(nameof(asset));}
            string fullPath=VirtualGeometryPagePaths.Resolve(asset.PageRelativePath);
            if(!File.Exists(fullPath)){throw new FileNotFoundException("変換データ(page)が見つかりません。元のモデルを再インポートすると作り直されます。",fullPath);}
            using(var header=new BinaryReader(File.OpenRead(fullPath))){
                header.ReadUInt32();uint version=header.ReadUInt32();
                if(VirtualGeometryStreamCodec.IsSupportedVersion(version)&&mode==VirtualGeometryStreamingMode.Streaming){return LoadStreaming(fullPath,settings);}
            }
            return Load(VirtualGeometryPageCodec.Read(File.ReadAllBytes(fullPath)));
        }

        /// <summary>メモリ上の page(変換データを持たない手続き生成の形、例えば地形の共有 grid)から、全部を常駐させた GPU 資源を作る。</summary>
        /// <summary>
        /// 動的な頂点の pool を使う page(地形の Cell)。階層と index は雛形の page(<see cref="Load(VirtualGeometryPage)"/> と同じ)で、頂点は外の buffer(32 B、頂点は instance ごとに
        /// <see cref="VirtualGeometryDrawPlacement.VertexBase"/> から並ぶ)、cluster の bounds は Cell ごとの表(外の buffer)から読む。外の buffer はこの page が持たない。
        /// </summary>
        internal static VirtualGeometryGpuPage LoadDynamic(VirtualGeometryPage template,GraphicsBuffer vertices,GraphicsBuffer dynamicBounds,int clustersPerCell){
            if(vertices==null||dynamicBounds==null||clustersPerCell<=0){throw new ArgumentException("頂点と bounds の buffer が要ります。");}
            VirtualGeometryGpuPage result=Load(template);
            // 雛形の頂点(圧縮)は使わないので、外の pool の頂点へ差し替える。
            result.VertexBuffer.Dispose();
            result.VertexBuffer=vertices;result.ownsVertexBuffer=false;result.VerticesCompressed=false;
            result.DynamicBoundsBuffer=dynamicBounds;result.DynamicClusterCount=clustersPerCell;
            return result;
        }

        internal static VirtualGeometryGpuPage Load(VirtualGeometryPage page)=>LoadCore(page,null,null);

        private static VirtualGeometryGpuPage LoadCore(VirtualGeometryPage page,GraphicsBuffer sharedAttributes,GraphicsBuffer sharedPositions){
            if(page==null){throw new ArgumentNullException(nameof(page));}
            if(page.Connection!=null){throw new NotSupportedException("Connected geometry requires a connected publication host; GPU integration is not accepted yet.");}
            if(page.Indices.Length==0||page.Clusters.Length==0){throw new InvalidDataException("Page has no drawable triangles.");}
            // 全部を常駐させる形式。全 asset の上限に収まらなければ作らない(全部か無しか)。
            VirtualGeometryVertexCompression.GetUvRange(page.Vertices,out Vector2 uvMinimum,out float uvExtent);
            bool uvPacked=VirtualGeometryVertexCompression.CanPackUv(uvExtent);
            bool shared=sharedAttributes!=null;
            long allBytes=shared?0:(long)page.Vertices.Length*VirtualGeometryVertexCompression.VertexBytes(uvPacked)+(long)page.Indices.Length*sizeof(uint);
            long reservedBytes=0;
            if(allBytes>0&&!VirtualGeometryGpuBudget.TryReserve(allBytes,allBytes,out reservedBytes)){
                throw new InvalidOperationException("GPU geometry の全体の上限("+VirtualGeometryGpuBudget.LimitBytes/1048576+" MiB)に、この asset(約 "+allBytes/1048576+" MiB)が収まりません(確保済み "+VirtualGeometryGpuBudget.ReservedBytes/1048576+" MiB)。");
            }
            VirtualGeometryGpuPage result=new VirtualGeometryGpuPage();
            result.reservedGpuBytes=reservedBytes;
            try{
                result.MaterialCount=page.MaterialCount;
                result.NodeCount=page.Nodes.Length;result.NodeLevels=ReadLevels(page.Nodes);
                result.SetVertexRange(page.Bounds);result.SetUvRange(uvMinimum,uvExtent);
                if(shared){
                    result.VertexBuffer=sharedAttributes;result.ownsVertexBuffer=false;result.VerticesCompressed=false;result.SharedPositionWords=sharedPositions;
                    result.sharedIndexTemplate=VirtualGeometrySharedIndexTemplates.Acquire(page.Indices);result.IndexBuffer=result.sharedIndexTemplate.Buffer;
                }else{
                    result.VertexBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(page.Vertices.Length*result.VertexWords),4);
                    result.IndexBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,page.Indices.Length,sizeof(uint));
                }
                result.ClusterBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,page.Clusters.Length,VirtualGeometryCluster.Stride);
                result.ArgumentsBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Raw|GraphicsBuffer.Target.IndirectArguments,Mathf.Max(1,page.MaterialCount*4),sizeof(uint));
                if(!shared){
                    var compressed=new uint[checked(page.Vertices.Length*result.VertexWords)];
                    VirtualGeometryVertexCompression.EncodeWords(page.Vertices,0,page.Vertices.Length,result.VertexMinimum,result.VertexExtent,result.VertexUvPacked,result.UvMinimum,result.UvExtent,compressed);
                    result.VertexBuffer.SetData(compressed);result.IndexBuffer.SetData(page.Indices);
                }
                result.ClusterBuffer.SetData(page.Clusters);
                if(page.Nodes.Length>0){
                    VirtualGeometryMaterialRange[] ranges=BuildMaterialRanges(page,out int visibleCapacity);
                    result.VisibleIndexCapacity=visibleCapacity;
                    result.PageCount=1;
                    foreach(var node in page.Nodes){result.PageCount=Math.Max(result.PageCount,checked((int)node.PageId+1));}
                    result.NodeBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,page.Nodes.Length,VirtualGeometryHierarchyNode.Stride);
                    result.MaterialRangeBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Mathf.Max(1,ranges.Length),VirtualGeometryMaterialRange.Stride);
                    result.PageResidencyBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,result.PageCount+page.Nodes.Length,sizeof(uint));
                    result.NodeBuffer.SetData(page.Nodes);
                    result.GroupLinkBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,page.GroupLinks.Length),4);
                    result.GroupLinkBuffer.SetData(page.GroupLinks.Length>0?page.GroupLinks:new uint[1]);
                    result.MaximumLevel=VirtualGeometryHierarchy.MaximumLevel(page.Nodes);
                    result.CreateLevelBuffer(page.Nodes,page.RootNodeIndices);
                    result.MaterialRangeBuffer.SetData(ranges);
                    uint[] residentPages=new uint[result.PageCount+page.Nodes.Length];for(int i=0;i<residentPages.Length;i++){residentPages[i]=1;}
                    result.PageResidencyBuffer.SetData(residentPages);
                    result.PageTableBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,result.PageCount,16);
                    result.PageTableBuffer.SetData(new VirtualGeometryPhysicalPage[result.PageCount]);
                    result.ArgumentsBuffer.Dispose();result.ArgumentsBuffer=null;
                }else{
                    result.LegacyDebugBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,16);result.ArgumentsBuffer.SetData(BuildLegacyArguments(page));
                }
                return result;
            }catch{
                result.Dispose();throw;
            }
        }

        private void CreateLevelBuffer(VirtualGeometryHierarchyNode[] nodes,uint[] roots){
            uint[] sorted=VirtualGeometryHierarchy.SortByLevel(nodes,out int[] starts);
            Vector4[] chunks=VirtualGeometryHierarchy.BuildGroupChunks(nodes,sorted,starts,roots);
            this.ChunkBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(2,chunks.Length),16);
            this.ChunkBuffer.SetData(chunks.Length>0?chunks:new Vector4[2]);
            this.LevelStarts=starts;
            var startValues=new uint[starts.Length];for(int i=0;i<starts.Length;i++){startValues[i]=(uint)starts[i];}
            this.LevelStartBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,startValues.Length,4);this.LevelStartBuffer.SetData(startValues);
            int top=starts.Length-1;
            while(top-1>=1&&starts[top]-starts[top-1]<=TopLevelThreads){top--;}
            this.TopMinimumLevel=Math.Max(1,top);
            this.LevelNodeBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,sorted.Length),4);
            this.LevelNodeBuffer.SetData(sorted.Length>0?sorted:new uint[1]);
        }

        private static uint[] ReadLevels(VirtualGeometryHierarchyNode[] nodes){
            uint[] levels=new uint[nodes.Length];for(int i=0;i<nodes.Length;i++){levels[i]=nodes[i].Level;}return levels;
        }

        private static VirtualGeometryMaterialRange[] BuildMaterialRanges(VirtualGeometryPage page,out int visibleCapacity){
            VirtualGeometryMaterialRange[] ranges=new VirtualGeometryMaterialRange[page.MaterialCount];
            uint outputStart=0;
            for(int material=0;material<page.MaterialCount;material++){
                uint capacity=0;
                for(int nodeIndex=0;nodeIndex<page.Nodes.Length;nodeIndex++){
                    VirtualGeometryHierarchyNode node=page.Nodes[nodeIndex];
                    if(node.MaterialSlot!=material||node.ChildCount!=0){continue;}
                    for(uint clusterOffset=0;clusterOffset<node.ClusterCount;clusterOffset++){
                        capacity=checked(capacity+page.Clusters[node.FirstCluster+clusterOffset].IndexCount);
                    }
                }
                uint root=page.RootNodeIndices[material];
                if((root==uint.MaxValue)!=(capacity==0)){throw new InvalidDataException("Hierarchy root and leaf capacity disagree.");}
                ranges[material]=new VirtualGeometryMaterialRange{OutputStart=outputStart,OutputCapacity=capacity,RootNode=root};
                outputStart=checked(outputStart+capacity);
            }
            for(int nodeIndex=0;nodeIndex<page.Nodes.Length;nodeIndex++){
                VirtualGeometryHierarchyNode node=page.Nodes[nodeIndex];
                uint representationCount=0;
                for(uint clusterOffset=0;clusterOffset<node.ClusterCount;clusterOffset++){
                    representationCount=checked(representationCount+page.Clusters[node.FirstCluster+clusterOffset].IndexCount);
                }
                if(representationCount>ranges[node.MaterialSlot].OutputCapacity){throw new InvalidDataException("Hierarchy representation exceeds its material output capacity.");}
            }
            visibleCapacity=checked((int)outputStart);
            return ranges;
        }

        private static uint[] BuildInitialArguments(VirtualGeometryMaterialRange[] ranges){
            uint[] arguments=new uint[Mathf.Max(1,ranges.Length*4)];
            for(int material=0;material<ranges.Length;material++){
                int offset=material*4;
                arguments[offset]=0;arguments[offset+1]=1;arguments[offset+2]=ranges[material].OutputStart;arguments[offset+3]=0;
            }
            return arguments;
        }

        private static uint[] BuildLegacyArguments(VirtualGeometryPage page){
            uint[] arguments=new uint[Mathf.Max(1,page.MaterialCount*4)];
            uint[] starts=new uint[page.MaterialCount];uint[] ends=new uint[page.MaterialCount];bool[] seen=new bool[page.MaterialCount];
            foreach(VirtualGeometryCluster cluster in page.Clusters){
                int material=(int)cluster.MaterialSlot;
                if(!seen[material]){starts[material]=cluster.FirstIndex;ends[material]=cluster.FirstIndex+cluster.IndexCount;seen[material]=true;}
                else{
                    if(cluster.FirstIndex!=ends[material]){throw new InvalidDataException("Material cluster ranges are not contiguous.");}
                    ends[material]+=cluster.IndexCount;
                }
            }
            for(int material=0;material<page.MaterialCount;material++){
                int offset=material*4;
                arguments[offset]=seen[material]?ends[material]-starts[material]:0;arguments[offset+1]=1;
                arguments[offset+2]=seen[material]?starts[material]:0;arguments[offset+3]=0;
            }
            return arguments;
        }

        // page × camera(主画面か影か)ごとの選択の状態。同じ page を同じ camera から描く instance は同じ batch を共有する。
        private readonly List<VirtualGeometrySelectionBatch> batches=new List<VirtualGeometrySelectionBatch>();
        public VirtualGeometrySelectionBatch FindBatch(Camera camera,bool shadow){
            for(int i=0;i<this.batches.Count;i++){
                VirtualGeometrySelectionBatch batch=this.batches[i];
                if(batch.Shadow==shadow&&ReferenceEquals(batch.Camera,camera)){return batch;}
            }
            return null;
        }
        public VirtualGeometrySelectionBatch GetBatch(Camera camera,bool shadow){
            VirtualGeometrySelectionBatch batch=this.FindBatch(camera,shadow);
            if(batch!=null){return batch;}
            batch=new VirtualGeometrySelectionBatch(this,camera,shadow);this.batches.Add(batch);
            return batch;
        }
        public int MainBatchCount{get{int count=0;foreach(var batch in this.batches){if(!batch.Shadow){count++;}}return count;}}
        public long BatchBytes{get{long bytes=0;foreach(var batch in this.batches){bytes+=batch.Bytes;}return bytes;}}
        /// <summary>破棄された camera の batch を捨てる。</summary>
        public void PruneBatches(){
            for(int i=this.batches.Count-1;i>=0;i--){
                if(this.batches[i].Camera==null){this.batches[i].Dispose();this.batches.RemoveAt(i);}
            }
        }
        /// <summary>instance が外れたとき、その slot を空ける。</summary>
        public void ReleaseInstance(IVirtualGeometryDrawable instance){
            foreach(var batch in this.batches){batch.ReleaseInstance(instance);}
        }

        public void Dispose(){
            this.DisposeStreaming();this.ReleaseGpuBudget();
            if(this.ownsVertexBuffer){this.VertexBuffer?.Dispose();}this.VertexBuffer=null;this.DynamicBoundsBuffer=null;
            if(this.sharedIndexTemplate!=null){this.sharedIndexTemplate.Dispose();this.sharedIndexTemplate=null;}
            else if(!this.PackedPool){this.IndexBuffer?.Dispose();}
            this.IndexBuffer=null;
            this.LegacyDebugBuffer?.Dispose();this.LegacyDebugBuffer=null;this.ClusterBuffer?.Dispose();this.ClusterBuffer=null;
            this.NodeBuffer?.Dispose();this.NodeBuffer=null;this.GroupLinkBuffer?.Dispose();this.GroupLinkBuffer=null;this.LevelNodeBuffer?.Dispose();this.ChunkBuffer?.Dispose();this.ChunkBuffer=null;this.LevelNodeBuffer=null;this.LevelStartBuffer?.Dispose();this.LevelStartBuffer=null;
            this.MaterialRangeBuffer?.Dispose();this.MaterialRangeBuffer=null;
            this.PageResidencyBuffer?.Dispose();this.PageResidencyBuffer=null;
            foreach(var batch in this.batches){batch.Dispose();}this.batches.Clear();
            this.ArgumentsBuffer?.Dispose();this.ArgumentsBuffer=null;
        }
    }
}
