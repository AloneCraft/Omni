using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using VirtualizedGeometry;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    public abstract partial class PlanetLayerSource{
        [SerializeField] private bool indexedTerrain=false;
        /// <summary>対応した材質・property供給元で、共有indexのクラスタinstance描画を使う。移行中は既定無効。</summary>
        public bool IndexedTerrain{get=>this.indexedTerrain;set{if(this.indexedTerrain==value){return;}if(!value&&this.UsePackedTerrainStorage){throw new InvalidOperationException("Disable packed terrain before disabling indexed rendering.");}this.indexedTerrain=value;if(!value){this.ClearIndexedGpu();}this.drawSet?.Invalidate();}}
        protected virtual bool SupportsIndexedTerrain=>false;
        public string IndexedTerrainReason{get;private set;}
        private readonly Dictionary<Camera,IndexedState> indexedStates=new Dictionary<Camera,IndexedState>();
        private readonly List<Camera> indexedExpired=new List<Camera>();
        private ComputeShader indexedCullShader;

        private sealed class IndexedState:IDisposable{
            public PlanetIndexedBatch Batch;
            public PlanetIndexedBatch PrepassBatch;
            public PlanetClusterRecord[] Records;
            public int[] Slots;
            public LogicalVector3 DrawOrigin;public GpuAnchorPlan AnchorPlan;
            public readonly MaterialPropertyBlock Properties=new MaterialPropertyBlock();
            public IndexedDrawable Drawable;
            public long GpuForwardRecordings,GpuPrepassRecordings;public int Count;public ulong Revision;public readonly List<GpuIndexedEntry> GpuEntries=new List<GpuIndexedEntry>();
            public void Dispose(){Drawable.Active=false;foreach(var entry in GpuEntries){entry.Dispose();}GpuEntries.Clear();Batch.Dispose();PrepassBatch?.Dispose();}
        }

        private sealed class IndexedDrawable:IVirtualGeometryIndexedTerrain{
            private readonly PlanetLayerSource owner;
            public readonly IndexedState State;
            public VirtualGeometryDrawPlacement Placement;
            public bool Active;
            public IndexedDrawable(PlanetLayerSource owner,IndexedState state){this.owner=owner;State=state;}
            public bool IsAlive=>Active&&owner!=null&&owner.isActiveAndEnabled&&owner.IndexedTerrain&&owner.SupportsIndexedTerrain&&owner.HasIndexedPasses();
            public int Layer=>owner.gameObject.layer;
            public bool EnableFrustumCulling=>owner.EnableFrustumCulling;
            // HZBは新経路の次の接続。既存と同じforward/depthの面は維持する。
            public bool EnableOcclusionCulling=>false;
            public float LodErrorThresholdPixels=>1f;
            public float LodHysteresis=>0.1f;
            public VirtualGeometryDebugView DebugView=>VirtualGeometryDebugView.None;
            public PlanetIndexedBatch GetIndexedBatch(bool prepass)=>prepass?State.PrepassBatch:State.Batch;
            public bool TryPrepareGpuRecords(UnityEngine.Rendering.RenderGraphModule.RenderGraph graph,bool prepass,out PlanetGpuIndexedDraw draw)=>owner.TryPrepareGpuIndexed(State,graph,prepass,out draw);
            public void AbortGpuRecords(string reason)=>owner.AbortIndexedGpu(reason);
            public ComputeShader IndexedCullShader=>owner.indexedCullShader;
            public GraphicsBuffer TerrainVertices=>owner.PoolVertices;
            public GraphicsBuffer TerrainBounds=>owner.ClusterBounds;
            public GraphicsBuffer TerrainWords=>owner.TerrainStorageWords;
            public GraphicsBuffer TerrainStorage=>owner.TerrainStorageRecords;
            public bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage page){page=owner.dynamicPage;return IsAlive&&page!=null;}
            public bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] cameraPlanes,out VirtualGeometryDrawPlacement placement){placement=Placement;return IsAlive;}
            public bool TryResolveDrawMaterial(int slot,out Material material,out int pass){
                material=owner.resolvedMaterial;pass=material!=null?material.FindPass("VirtualGeometryForwardTerrain"):-1;
                return slot==0&&pass>=0;
            }
            public void MarkVirtualDrawn(){}
        }

        // 既存の選択・親フォールバックをそのまま使い、Cellの配置/MPBだけをbatchへ置換する。
        private bool HasIndexedPasses(){
            return resolvedMaterial!=null&&resolvedMaterial.FindPass("VirtualGeometryForwardTerrain")>=0&&
                resolvedMaterial.FindPass("VirtualGeometryDepthOnlyTerrain")>=0&&resolvedMaterial.FindPass("VirtualGeometryDepthNormalsTerrain")>=0;
        }

        private bool TryCollectIndexed(Camera camera,IPlanetPlacement placement,in PlanetPlacementFrame frame,in PlanetSelectionView selectionView,
            List<IVirtualGeometryDrawable> drawables,out IVirtualGeometryDrawable aggregate,out int used,out int notReady,out int skipped,
            out long describeTicks,out long propertyTicks){
            aggregate=null;used=0;notReady=0;skipped=0;describeTicks=0;propertyTicks=0;
            if(!indexedTerrain){ClearIndexedGpu();IndexedTerrainReason="disabled";return false;}
            if(!SupportsIndexedTerrain){ClearIndexedGpu();IndexedTerrainReason="property source has no anchor contract";return false;}
            if(!HasIndexedPasses()){ClearIndexedGpu();IndexedTerrainReason="material missing indexed forward/depth/normals pass";return false;}
            if(indexedCullShader==null){indexedCullShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainCull");}
            if(indexedCullShader==null){ClearIndexedGpu();IndexedTerrainReason="cull shader unavailable";return false;}
            if(!indexedCullShader.HasKernel("Reset")||!indexedCullShader.HasKernel("Cull")){ClearIndexedGpu();IndexedTerrainReason="cull kernels unavailable";return false;}
            try{
                if(!indexedStates.TryGetValue(camera,out IndexedState state)){
                    // poolに置けるslot以上を選択して描くことはない。binding上限は超過前に拒否し、旧経路へ戻す。
                    var batch=new PlanetIndexedBatch(this.Layout.CellQuads,PoolCapacity,PoolCapacity,128L*1024*1024);
                    PlanetIndexedBatch prepassBatch;
                    try{prepassBatch=new PlanetIndexedBatch(this.Layout.CellQuads,PoolCapacity,PoolCapacity,128L*1024*1024);}
                    catch{batch.Dispose();throw;}
                    state=new IndexedState{Batch=batch,PrepassBatch=prepassBatch,Records=new PlanetClusterRecord[PoolCapacity],Slots=new int[PoolCapacity]};
                    state.Drawable=new IndexedDrawable(this,state);indexedStates.Add(camera,state);
                }
                int count=0,skipCount=0,anchorSlot=-1;float closest=float.PositiveInfinity;
                for(int i=0;i<output.Count;i++){
                    PlanetCellKey key=output[i];
                    if(!slotByKey.TryGetValue(key,out int slot)||!IsReady(slot)){
                        IndexedTerrainReason="selected cell not ready";return false;
                    }
                    if(SkipDraw(slot)){skipCount++;continue;}
                    state.Slots[count++]=slot;
                    Vector3 relative=selector.OriginFromCamera(in selectionView,in key);
                    float distance=relative.sqrMagnitude;
                    if(anchorSlot<0||distance<closest){anchorSlot=slot;closest=distance;}
                }
                if(count==0){IndexedTerrainReason="empty cut";skipped=skipCount;return true;}
                PlanetCellFrame anchor=cellFrames[anchorSlot];state.DrawOrigin=anchor.Origin;
                // 先に全差分を検査する。途中で配置できない場合も選択集合の一部だけを落とさない。
                for(int i=0;i<count;i++){
                    int slot=state.Slots[i];
                    if(!LogicalVector3.TrySubtract(cellFrames[slot].Origin,anchor.Origin,out LogicalVector3 delta)||
                        !delta.TryToFloat3(out Unity.Mathematics.float3 relative)){
                        IndexedTerrainReason="anchor relative origin unavailable";return false;
                    }
                    state.Records[slot].OriginPadding=new Vector4(relative.x,relative.y,relative.z,0);
                }
                state.Properties.Clear();
                long before=Stopwatch.GetTimestamp();
                if(!placement.Describe(in frame,in anchor,out Matrix4x4 objectToWorld,out Matrix4x4 objectToCull,state.Properties)){
                    IndexedTerrainReason="anchor placement unavailable";return false;
                }
                describeTicks=Stopwatch.GetTimestamp()-before;
                before=Stopwatch.GetTimestamp();
                WriteCellProperties(state.Properties,anchorSlot,in anchor);
                for(int i=0;i<count;i++){
                    int slot=state.Slots[i];
                    ResolveMorph(slot,in selectionView,out Vector4 morph,out Vector4 info,out Vector4 offset);
                    offset.w=keyBySlot[slot].Face;
                    state.Records[slot].Morph=morph;state.Records[slot].MorphInfo=info;state.Records[slot].MorphOffsetFace=offset;
                    Vector4 origin=state.Records[slot].OriginPadding;origin.w=currentMorphPadding;state.Records[slot].OriginPadding=origin;
                }
                state.Count=count;state.Revision=checked(state.Revision+1);
                state.Batch.CollectDrawDiagnostics=this.CollectDrawDiagnostics;
                state.Batch.Upload(state.Slots,count,state.Records);
                // prepassとforwardは同じGraphの別Record。可視一覧/引数を書き換えるbufferを分け、importの別名で依存を失わない。
                state.PrepassBatch.UploadFrom(state.Batch);
                propertyTicks=Stopwatch.GetTimestamp()-before;
                state.Drawable.Placement=PlanetCellDrawSet.MakePlacement(objectToWorld,objectToCull,in frame,state.Properties,Vector3.zero);
                state.Drawable.Active=true;
                for(int i=0;i<count;i++){int slot=state.Slots[i];OnCellDrawn(slot,in cellFrames[slot]);}
                used=count;skipped=skipCount;aggregate=state.Drawable;drawables.Add(aggregate);IndexedTerrainReason=null;
                return true;
            }catch(Exception error){
                // CPU選択を変えず、batchの作成不能はLayer全体を従来の描画へ戻す。診断に理由を残す。
                IndexedTerrainReason=error.GetType().Name+": "+error.Message;
                PrepareMorph();used=0;notReady=0;skipped=0;describeTicks=0;propertyTicks=0;
                return false;
            }
        }

        /// <summary>指定CameraのForward描画引数。frame付きの過去sampleで、失敗はerrorで区別する。</summary>
        public bool TryGetIndexedDrawDiagnostics(Camera camera,out PlanetIndexedDrawDiagnostics sample,out string error){
            sample=default;error=null;
            if(!indexedTerrain||camera==null||!indexedStates.TryGetValue(camera,out var state)){return false;}
            var batch=state.Batch;
            if(GpuTerrainRecords){foreach(var entry in state.GpuEntries){var candidate=entry.Resources.Batch;if(!entry.Retired&&candidate.DrawDiagnosticsSequence>batch.DrawDiagnosticsSequence){batch=candidate;}}}
            sample=batch.LastDrawDiagnostics;error=batch.DrawDiagnosticsError;return sample.IsValid;
        }
        private string DescribeDrawDiagnostics(Camera camera,bool indexed){
            if(!indexed){return " drawPath=legacy droppedClusters="+DroppedClusters+" demandIndices="+DemandedIndices+" visibleIndexCapacity="+VisibleIndexCapacityForDiagnostics;}
            bool valid=TryGetIndexedDrawDiagnostics(camera,out var sample,out string error);
            if(error!=null){return " drawPath=indexed drawStats=error diagnosticError="+error;}
            if(!valid){return " drawPath=indexed drawStats=unavailable";}
            return " drawPath=indexed drawStats=ready drawFrame="+sample.Frame+" drawSelected="+sample.SelectedCells+
                " gridInstances="+sample.GridInstances+" skirtInstances="+sample.SkirtInstances+" trianglesSubmitted="+sample.SubmittedTriangles;
        }

        private void ClearIndexedStates(){
            ClearIndexedGpu();
            foreach(var state in indexedStates.Values){state.Dispose();}
            indexedStates.Clear();indexedCullShader=null;
        }
        private void SweepIndexedStates(){
            indexedExpired.Clear();foreach(Camera camera in indexedStates.Keys){if(camera==null){indexedExpired.Add(camera);}}
            foreach(Camera camera in indexedExpired){indexedStates[camera].Dispose();indexedStates.Remove(camera);}
        }
    }
}
