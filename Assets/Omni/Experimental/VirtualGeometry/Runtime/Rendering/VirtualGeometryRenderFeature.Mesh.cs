using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace VirtualizedGeometry{
    // ビルド済みmesh(VirtualGeometryRenderer)の階層選択と描画。同じ page を同じ camera から描く instance は、1 つの batch(VirtualGeometrySelectionBatch)にまとめて、
    // 階層選択を 1 回の dispatch(y または z が instance の slot)で行う。instance の数に比べて、dispatch と RenderGraph の記録の数が増えない。
    public sealed partial class VirtualGeometryRenderFeature{
        private sealed partial class DrawPass{
            private static readonly ProfilerMarker ProviderMarker=new ProfilerMarker("VG.CollectProviders");
            private static readonly ProfilerMarker GateMarker=new ProfilerMarker("VG.GateAndGroup");
            private static readonly ProfilerMarker PageMarker=new ProfilerMarker("VG.PrepareMeshPages");
            private static readonly int InstancesId=Shader.PropertyToID("_VGInstances");
            private static readonly int RowCountId=Shader.PropertyToID("_VGRowCount");
            private static readonly int RowBaseId=Shader.PropertyToID("_VGRowBase");
            private static readonly int PhaseId=Shader.PropertyToID("_VGPhase");
            private static readonly int VisibleCapacityId=Shader.PropertyToID("_VGVisibleCapacity");
            private static readonly int RowStateId=Shader.PropertyToID("_VGRowState");
            private readonly Dictionary<GraphicsBuffer,BufferHandle> canonicalImports=new Dictionary<GraphicsBuffer,BufferHandle>();
            private static readonly int TotalsId=Shader.PropertyToID("_VGTotals");
            private static readonly int VisibleListId=Shader.PropertyToID("_VGVisibleList");
            private static readonly int ListCapacityId=Shader.PropertyToID("_VGListCapacity");
            private static readonly int CopyArgsId=Shader.PropertyToID("_VGCopyArgs");
            private static readonly int IndexPackedId=Shader.PropertyToID("_VGIndexPacked");
            private static readonly int PackedPoolId=Shader.PropertyToID("_VGPackedPool");
            private static readonly int ChunksId=Shader.PropertyToID("_VGChunks");
            private static readonly int ChunkPruneId=Shader.PropertyToID("_VGChunkPrune");
            private static readonly int VisibleDebugId=Shader.PropertyToID("_VGVisibleDebug");

            private static readonly int DynamicBoundsId=Shader.PropertyToID("_VGDynamicBounds");
            private static readonly int DynamicClustersId=Shader.PropertyToID("_VGDynamicClusters");
            private readonly int refineTopKernel=-1;
            private readonly int scanKernel=-1;
            private static readonly int LevelStartsId=Shader.PropertyToID("_VGLevelStarts");
            private static readonly int TopMinLevelId=Shader.PropertyToID("_VGTopMinLevel");
            private static readonly int IndependentCutId=Shader.PropertyToID("_VGIndependentCut");
            private static readonly int TopMaxLevelId=Shader.PropertyToID("_VGTopMaxLevel");
            private readonly int assignKernel=-1;
            private readonly int finalizeKernel=-1;

            /// <summary>1 つの batch(page × camera)の、階層選択の 1 回分の入力。instance ごとの値は Instances(slot が添字)。</summary>
            private sealed class BatchPassData{
                public VirtualGeometrySelectionBatch Batch;
                public VirtualGeometryGpuPage Page;
                // 描画の記録のときに決めた値を、passの実行まで持つ(cascade ごとに別の配列を持つ)。
                public VirtualGeometryInstanceData[] Instances=new VirtualGeometryInstanceData[1];
                public int Capacity;
                public bool AnyOcclusion;
                public BufferHandle Chunks,VisibleList,CopyArgs,InstanceBuffer,PageTable,Requests,CullingStatistics,Debug,GroupLinks,LevelNodes,ClusterOutput,ClusterOutputB,ClusterVisible;
                public BufferHandle SourceIndices,Clusters,Nodes,MaterialRanges,PageResidency,VisibleIndices,RefinementState,SelectionFlags,Arguments,RowState,Totals;
                public TextureHandle Hzb;
                public Vector4 ScreenSize,HzbSize;
                public int Streaming,RequestCapacity,ReversedZ,Orthographic;
                public bool CanUseIndependentCut;
                public float TextureYSign,ProjectionScale;
                public int MaterialCount,NodeCount,PageCount,ClusterCount,RowCount,VisibleCapacity;
                public int[] LevelStarts;public int MaximumLevel;public int TopMinimumLevel;public BufferHandle LevelStartBuffer;
                public ComputeShader Shader;
                public int ResetKernel,RefineKernel,RefineTopKernel,SelectKernel,ScanKernel,AssignKernel,FinalizeKernel,CopyKernel,CopyListKernel,DeferredKernel;
                public int VisibleListCapacity;
                public bool IndexPacked;
                public bool PackedPool;

                /// <summary>buffer の handle と page・batch の値を写す(instance の表 Instances は写さない)。</summary>
                public void CopyHandlesFrom(BatchPassData other){
                    this.Batch=other.Batch;this.Page=other.Page;this.Capacity=other.Capacity;
                    this.InstanceBuffer=other.InstanceBuffer;this.PageTable=other.PageTable;this.Requests=other.Requests;this.CullingStatistics=other.CullingStatistics;this.Debug=other.Debug;
                    this.GroupLinks=other.GroupLinks;this.LevelNodes=other.LevelNodes;this.Chunks=other.Chunks;this.ClusterOutput=other.ClusterOutput;this.ClusterOutputB=other.ClusterOutputB;this.ClusterVisible=other.ClusterVisible;
                    this.SourceIndices=other.SourceIndices;this.Clusters=other.Clusters;this.Nodes=other.Nodes;this.MaterialRanges=other.MaterialRanges;this.PageResidency=other.PageResidency;
                    this.VisibleIndices=other.VisibleIndices;this.RefinementState=other.RefinementState;this.SelectionFlags=other.SelectionFlags;this.Arguments=other.Arguments;this.RowState=other.RowState;this.Totals=other.Totals;
                    this.Hzb=other.Hzb;this.ScreenSize=other.ScreenSize;this.HzbSize=other.HzbSize;
                    this.Streaming=other.Streaming;this.CanUseIndependentCut=other.CanUseIndependentCut;this.RequestCapacity=other.RequestCapacity;this.ReversedZ=other.ReversedZ;this.Orthographic=other.Orthographic;
                    this.TextureYSign=other.TextureYSign;this.ProjectionScale=other.ProjectionScale;
                    this.MaterialCount=other.MaterialCount;this.NodeCount=other.NodeCount;this.PageCount=other.PageCount;this.ClusterCount=other.ClusterCount;this.RowCount=other.RowCount;this.VisibleCapacity=other.VisibleCapacity;
                    this.LevelStarts=other.LevelStarts;this.MaximumLevel=other.MaximumLevel;this.TopMinimumLevel=other.TopMinimumLevel;this.LevelStartBuffer=other.LevelStartBuffer;this.RefineTopKernel=other.RefineTopKernel;
                    this.Shader=other.Shader;this.ResetKernel=other.ResetKernel;this.RefineKernel=other.RefineKernel;this.SelectKernel=other.SelectKernel;this.ScanKernel=other.ScanKernel;
                    this.AssignKernel=other.AssignKernel;this.FinalizeKernel=other.FinalizeKernel;this.CopyKernel=other.CopyKernel;this.CopyListKernel=other.CopyListKernel;this.DeferredKernel=other.DeferredKernel;this.VisibleList=other.VisibleList;this.CopyArgs=other.CopyArgs;this.VisibleListCapacity=other.VisibleListCapacity;this.IndexPacked=other.IndexPacked;this.PackedPool=other.PackedPool;
                    this.AnyOcclusion=false;
                }
            }
            private sealed class BatchPassBatch{public List<BatchPassData> Items;public int Start,End;}
            // 項目は使い回す。graphの実行は同じcameraのRecordの直後で、次のcameraのRecordより前に終わる。
            private readonly List<BatchPassData> batchItems=new List<BatchPassData>();private int batchCount;

            private BatchPassData AcquireBatch(){
                if(this.batchCount==this.batchItems.Count){this.batchItems.Add(new BatchPassData());}
                return this.batchItems[this.batchCount++];
            }

            /// <summary>同じ page を描く instance の、この frame の一覧(slot はその並び)。</summary>
            private sealed class MeshFrame{
                public VirtualGeometryGpuPage Page;
                public readonly List<IVirtualGeometryDrawable> Instances=new List<IVirtualGeometryDrawable>();
                public readonly List<VirtualGeometryDrawPlacement> Placed=new List<VirtualGeometryDrawPlacement>();
                public int[] Slots=new int[4];
                // 影の段で使う(cascade をまたいで、同じ batch の buffer の handle を 1 回だけ import する)。
                public VirtualGeometrySelectionBatch Batch;public BatchPassData Template,Imported;public BufferHandle ShadowVertices;
                public void Reset(VirtualGeometryGpuPage page){this.Page=page;this.Instances.Clear();this.Placed.Clear();this.Batch=null;this.Imported=null;}
            }
            private readonly List<MeshFrame> meshFrames=new List<MeshFrame>();private int meshFrameCount;
            private readonly List<IVirtualGeometryDrawable> drawableCandidates=new List<IVirtualGeometryDrawable>();
            private MeshFrame AcquireFrame(VirtualGeometryGpuPage page){
                for(int i=0;i<this.meshFrameCount;i++){if(ReferenceEquals(this.meshFrames[i].Page,page)){return this.meshFrames[i];}}
                if(this.meshFrameCount==this.meshFrames.Count){this.meshFrames.Add(new MeshFrame());}
                MeshFrame frame=this.meshFrames[this.meshFrameCount++];frame.Reset(page);
                return frame;
            }

            private static void SetBatchUniforms(BatchPassData input,ComputeCommandBuffer cmd){
                ComputeShader shader=input.Shader;
                cmd.SetComputeIntParam(shader,StreamingId,input.Streaming);
                cmd.SetComputeIntParam(shader,RequestCapacityId,input.RequestCapacity);
                cmd.SetComputeIntParam(shader,MaterialCountId,input.MaterialCount);
                cmd.SetComputeIntParam(shader,NodeCountId,input.NodeCount);
                cmd.SetComputeIntParam(shader,PageCountId,input.PageCount);
                cmd.SetComputeIntParam(shader,ClusterCountId,input.ClusterCount);
                cmd.SetComputeIntParam(shader,RowCountId,input.RowCount);
                cmd.SetComputeIntParam(shader,VisibleCapacityId,input.VisibleCapacity);
                cmd.SetComputeFloatParam(shader,ProjectionScaleId,input.ProjectionScale);
                cmd.SetComputeIntParam(shader,OrthographicId,input.Orthographic);
                cmd.SetComputeIntParam(shader,IndexPackedId,input.IndexPacked?1:0);
                cmd.SetComputeIntParam(shader,PackedPoolId,input.PackedPool?1:0);
            }

            // 選択の前に、node・cluster・material・page ごとの状態を戻し、instance の表を上げる(別 pass にして、GPU 時間を選択と分けて測れるようにする)。
            private static void ExecuteBatchReset(BatchPassData input,ComputeGraphContext context){
                ComputeShader shader=input.Shader;ComputeCommandBuffer cmd=context.cmd;
                cmd.SetBufferData((GraphicsBuffer)input.InstanceBuffer,input.Instances,0,0,input.Capacity);
                SetBatchUniforms(input,cmd);
                int kernel=input.ResetKernel;
                cmd.SetComputeBufferParam(shader,kernel,RequestsId,input.Requests);
                cmd.SetComputeBufferParam(shader,kernel,CullingStatisticsId,input.CullingStatistics);
                cmd.SetComputeBufferParam(shader,kernel,SelectionFlagsId,input.SelectionFlags);
                cmd.SetComputeBufferParam(shader,kernel,ArgumentsId,input.Arguments);
                cmd.SetComputeBufferParam(shader,kernel,RefinementStateId,input.RefinementState);
                cmd.SetComputeBufferParam(shader,kernel,ClusterOutputId,input.ClusterOutput);
                cmd.SetComputeBufferParam(shader,kernel,ClusterOutputBId,input.ClusterOutputB);
                cmd.SetComputeBufferParam(shader,kernel,TotalsId,input.Totals);
                int resetGroups=(Mathf.Max(Mathf.Max(input.MaterialCount,input.ClusterCount),Mathf.Max(Mathf.Max(input.NodeCount,input.PageCount),4))+63)/64;
                cmd.DispatchCompute(shader,kernel,Mathf.Max(1,resetGroups),input.Capacity,1);
            }

            // 描く cluster を決める(段ごとの細分化 → cull して数える)。描画の領域の割り当てと可視 index のコピーは AllocateAndCopy。
            private static void ExecuteBatchSelect(BatchPassData input,ComputeGraphContext context){
                ComputeShader shader=input.Shader;ComputeCommandBuffer cmd=context.cmd;
                SetBatchUniforms(input,cmd);
                // 細分化の可否を、最粗の段から段ごとに決める(消費者は必ず上の段にあるので、段の順序だけで結果が決まる)。
                int refine=input.RefineKernel;
                cmd.SetComputeBufferParam(shader,refine,InstancesId,input.InstanceBuffer);
                cmd.SetComputeBufferParam(shader,refine,NodesId,input.Nodes);
                cmd.SetComputeBufferParam(shader,refine,ClustersId,input.Clusters);
                cmd.SetComputeBufferParam(shader,refine,MaterialRangesId,input.MaterialRanges);
                cmd.SetComputeBufferParam(shader,refine,PageResidencyId,input.PageResidency);
                cmd.SetComputeBufferParam(shader,refine,RefinementStateId,input.RefinementState);
                cmd.SetComputeBufferParam(shader,refine,GroupLinksId,input.GroupLinks);
                cmd.SetComputeBufferParam(shader,refine,RequestsId,input.Requests);
                cmd.SetComputeBufferParam(shader,refine,PageTableId,input.PageTable);
                cmd.SetComputeBufferParam(shader,refine,LevelNodesId,input.LevelNodes);
                cmd.SetComputeBufferParam(shader,refine,ChunksId,input.Chunks);
                // 既定は独立な判定(group ごと、ヒステリシスあり)。整合しない page(変換器の版が古い、streaming で page が揃っていない)は、従来の段ごとの判定。
                bool independent=VirtualGeometryDiagnostics.IndependentCut&&input.CanUseIndependentCut;
                cmd.SetComputeIntParam(shader,ChunkPruneId,0);
                cmd.SetComputeIntParam(shader,IndependentCutId,independent?(VirtualGeometryDiagnostics.IndependentHysteresis?2:1):0);
                // 最粗の側の段(group が少ない)は、1 つの thread group が続けて処理する。
                int lastLevel=input.MaximumLevel;
                if(independent){
                    // 独立な判定: 全 group を 1 回の dispatch で判定する(段ごとの順序が要らない)。
                    int allStart=input.LevelStarts[1];int allCount=input.LevelStarts[input.MaximumLevel+1]-allStart;
                    if(allCount>0){
                        // group を chunk(64 個)ごとに 1 thread group で判定し、chunk の誤差の最大から、どの group も細分化を望まないと分かる chunk は 1 つずつ判定せずに戻る(統計と結果は同じ)。
                        cmd.SetComputeIntParam(shader,ChunkPruneId,VirtualGeometryDiagnostics.GroupChunkPrune?1:0);
                        cmd.SetComputeIntParam(shader,LevelStartId,allStart);
                        cmd.SetComputeIntParam(shader,LevelCountId,allCount);
                        int refineRepeat=VirtualGeometryDiagnostics.RepeatKernel==1?VirtualGeometryDiagnostics.RepeatCount:1;
                        for(int r=0;r<refineRepeat;r++){cmd.DispatchCompute(shader,refine,(allCount+63)/64,input.Capacity,1);}
                    }
                    lastLevel=0;
                }else if(input.TopMinimumLevel<=input.MaximumLevel&&!VirtualGeometryDiagnostics.DisableTopLevelRefine){
                    int top=input.RefineTopKernel;
                    cmd.SetComputeBufferParam(shader,top,InstancesId,input.InstanceBuffer);
                    cmd.SetComputeBufferParam(shader,top,NodesId,input.Nodes);
                    cmd.SetComputeBufferParam(shader,top,ClustersId,input.Clusters);
                    cmd.SetComputeBufferParam(shader,top,MaterialRangesId,input.MaterialRanges);
                    cmd.SetComputeBufferParam(shader,top,PageResidencyId,input.PageResidency);
                    cmd.SetComputeBufferParam(shader,top,RefinementStateId,input.RefinementState);
                    cmd.SetComputeBufferParam(shader,top,GroupLinksId,input.GroupLinks);
                    cmd.SetComputeBufferParam(shader,top,RequestsId,input.Requests);
                    cmd.SetComputeBufferParam(shader,top,PageTableId,input.PageTable);
                    cmd.SetComputeBufferParam(shader,top,LevelNodesId,input.LevelNodes);
                    cmd.SetComputeBufferParam(shader,top,LevelStartsId,input.LevelStartBuffer);
                    cmd.SetComputeIntParam(shader,TopMinLevelId,input.TopMinimumLevel);
                    cmd.SetComputeIntParam(shader,TopMaxLevelId,input.MaximumLevel);
                    cmd.DispatchCompute(shader,top,1,input.Capacity,1);
                    lastLevel=input.TopMinimumLevel-1;
                }
                // 段 0(leaf)は細分化の入力を持たないので処理しない。
                for(int level=lastLevel;level>=1;level--){
                    int levelStart=input.LevelStarts[level];int levelCount=input.LevelStarts[level+1]-levelStart;
                    if(levelCount<=0){continue;}
                    cmd.SetComputeIntParam(shader,LevelStartId,levelStart);
                    cmd.SetComputeIntParam(shader,LevelCountId,levelCount);
                    cmd.DispatchCompute(shader,refine,(levelCount+63)/64,input.Capacity,1);
                }
                int select=input.SelectKernel;
                cmd.SetComputeBufferParam(shader,select,InstancesId,input.InstanceBuffer);
                cmd.SetComputeBufferParam(shader,select,ClustersId,input.Clusters);
                cmd.SetComputeBufferParam(shader,select,NodesId,input.Nodes);
                cmd.SetComputeBufferParam(shader,select,MaterialRangesId,input.MaterialRanges);
                cmd.SetComputeBufferParam(shader,select,PageResidencyId,input.PageResidency);
                cmd.SetComputeBufferParam(shader,select,RefinementStateId,input.RefinementState);
                cmd.SetComputeBufferParam(shader,select,SelectionFlagsId,input.SelectionFlags);
                cmd.SetComputeBufferParam(shader,select,ArgumentsId,input.Arguments);
                cmd.SetComputeBufferParam(shader,select,ClusterOutputId,input.ClusterOutput);
                cmd.SetComputeBufferParam(shader,select,ClusterVisibleId,input.ClusterVisible);
                cmd.SetComputeBufferParam(shader,select,CullingStatisticsId,input.CullingStatistics);
                // 動的な bounds は CPU が書く表で、この graph の中では書かないので、handle を介さず直接渡す。
                cmd.SetComputeBufferParam(shader,select,DynamicBoundsId,input.Page.DynamicBoundsOrDummy);
                cmd.SetComputeIntParam(shader,DynamicClustersId,input.Page.DynamicClusterCount);
                DispatchOverClusters(input,cmd,select);
                AllocateAndCopy(input,cmd,0,input.ClusterOutput);
            }

            // cluster ごとに 1 thread の kernel を、全 instance 分(z が slot)dispatch する(x は最大 65535 group)。
            private static void DispatchOverClusters(BatchPassData input,ComputeCommandBuffer cmd,int kernel){
                int clusterGroups=Mathf.Max(1,(input.ClusterCount+63)/64);
                cmd.DispatchCompute(input.Shader,kernel,Mathf.Min(clusterGroups,65535),(clusterGroups+65534)/65535,input.Capacity);
            }

            // 段 phase(0 = 1 パス目、1 = 2 パス目)の描く cluster に、可視 index の領域を割り当てて、index をコピーする。clusterOutput はその段の出力位置の buffer。
            private static void AllocateAndCopy(BatchPassData input,ComputeCommandBuffer cmd,int phase,BufferHandle clusterOutput){
                ComputeShader shader=input.Shader;
                cmd.SetComputeIntParam(shader,PhaseId,phase);
                cmd.SetComputeIntParam(shader,RowBaseId,phase*input.RowCount);
                // 行ごとの index の数から、領域の開始位置を詰めて決める。
                int scan=input.ScanKernel;
                cmd.SetComputeBufferParam(shader,scan,ArgumentsId,input.Arguments);
                cmd.SetComputeBufferParam(shader,scan,RowStateId,input.RowState);
                cmd.SetComputeBufferParam(shader,scan,TotalsId,input.Totals);
                int scanRepeat=VirtualGeometryDiagnostics.RepeatKernel==3?VirtualGeometryDiagnostics.RepeatCount:1;
                for(int r=0;r<scanRepeat;r++){cmd.DispatchCompute(shader,scan,1,1,1);}
                // cluster ごとに領域の中の位置を割り当てる。
                int assign=input.AssignKernel;
                cmd.SetComputeBufferParam(shader,assign,ClustersId,input.Clusters);
                cmd.SetComputeBufferParam(shader,assign,ClusterOutputId,clusterOutput);
                cmd.SetComputeBufferParam(shader,assign,ArgumentsId,input.Arguments);
                cmd.SetComputeBufferParam(shader,assign,RowStateId,input.RowState);
                cmd.SetComputeBufferParam(shader,assign,TotalsId,input.Totals);
                cmd.SetComputeBufferParam(shader,assign,VisibleListId,input.VisibleList);
                cmd.SetComputeIntParam(shader,ListCapacityId,input.VisibleListCapacity);
                DispatchOverClusters(input,cmd,assign);
                // 引数の index の数を、実際に割り当てた長さにする。
                int finalize=input.FinalizeKernel;
                cmd.SetComputeBufferParam(shader,finalize,ArgumentsId,input.Arguments);
                cmd.SetComputeBufferParam(shader,finalize,RowStateId,input.RowState);
                cmd.SetComputeBufferParam(shader,finalize,TotalsId,input.Totals);
                cmd.SetComputeBufferParam(shader,finalize,CopyArgsId,input.CopyArgs);
                cmd.DispatchCompute(shader,finalize,Mathf.Max(1,(input.RowCount+63)/64),1,1);
                // 割り当てた位置へ、可視 index を cluster ごとに並列にコピーする。
                bool compact=!VirtualGeometryDiagnostics.CopyAllClusters;
                int copy=compact?input.CopyListKernel:input.CopyKernel;
                cmd.SetComputeBufferParam(shader,copy,InstancesId,input.InstanceBuffer);
                cmd.SetComputeBufferParam(shader,copy,ClusterOutputId,clusterOutput);
                cmd.SetComputeBufferParam(shader,copy,ClustersId,input.Clusters);
                cmd.SetComputeBufferParam(shader,copy,SourceIndicesId,input.SourceIndices);
                cmd.SetComputeBufferParam(shader,copy,VisibleIndicesId,input.VisibleIndices);
                cmd.SetComputeBufferParam(shader,copy,PageTableId,input.PageTable);
                cmd.SetComputeBufferParam(shader,copy,VisibleDebugId,input.Debug);
                if(compact){
                    // 一覧に積んだ cluster の件数だけ起動する(Nanite の visible cluster list と同じ技法)。引数は FinalizeRows が書く。
                    cmd.SetComputeBufferParam(shader,copy,VisibleListId,input.VisibleList);
                    cmd.SetComputeBufferParam(shader,copy,TotalsId,input.Totals);
                    cmd.SetComputeIntParam(shader,ListCapacityId,input.VisibleListCapacity);
                    int copyRepeat=VirtualGeometryDiagnostics.RepeatKernel==2?VirtualGeometryDiagnostics.RepeatCount:1;
                    for(int r=0;r<copyRepeat;r++){cmd.DispatchCompute(shader,copy,(GraphicsBuffer)input.CopyArgs,(uint)(phase*16));}
                    return;
                }
                int copyGroupsX=Mathf.Min(Mathf.Max(1,input.ClusterCount),65535);
                int copyGroupsY=(Mathf.Max(1,input.ClusterCount)+65534)/65535;
                cmd.DispatchCompute(shader,copy,copyGroupsX,copyGroupsY,input.Capacity);
            }

            // 2 パス目の判定。1 パス目の描画を含む深度から作った HZB で、1 パス目に回した cluster が見えるかを調べ、見えるものだけ描画の領域を割り当てて index をコピーする。
            // 1 パス目で描いた cluster の「見えているか」も更新する(次のフレームの 1 パス目の入力)。
            private static void ExecuteBatchDeferred(BatchPassData input,ComputeGraphContext context){
                ComputeShader shader=input.Shader;ComputeCommandBuffer cmd=context.cmd;
                SetBatchUniforms(input,cmd);
                int kernel=input.DeferredKernel;
                cmd.SetComputeBufferParam(shader,kernel,InstancesId,input.InstanceBuffer);
                cmd.SetComputeBufferParam(shader,kernel,ClustersId,input.Clusters);
                cmd.SetComputeBufferParam(shader,kernel,ClusterOutputId,input.ClusterOutput);
                cmd.SetComputeBufferParam(shader,kernel,ClusterOutputBId,input.ClusterOutputB);
                cmd.SetComputeBufferParam(shader,kernel,ClusterVisibleId,input.ClusterVisible);
                cmd.SetComputeBufferParam(shader,kernel,ArgumentsId,input.Arguments);
                cmd.SetComputeBufferParam(shader,kernel,CullingStatisticsId,input.CullingStatistics);
                cmd.SetComputeBufferParam(shader,kernel,DynamicBoundsId,input.Page.DynamicBoundsOrDummy);
                cmd.SetComputeIntParam(shader,DynamicClustersId,input.Page.DynamicClusterCount);
                cmd.SetComputeTextureParam(shader,kernel,HzbId,input.Hzb);
                cmd.SetComputeVectorParam(shader,ScreenSizeId,input.ScreenSize);
                cmd.SetComputeVectorParam(shader,HzbSizeId,input.HzbSize);
                cmd.SetComputeIntParam(shader,ReversedZId,input.ReversedZ);
                cmd.SetComputeFloatParam(shader,DepthBiasId,0.00001f);
                cmd.SetComputeFloatParam(shader,TextureYSignId,input.TextureYSign);
                DispatchOverClusters(input,cmd,kernel);
                AllocateAndCopy(input,cmd,1,input.ClusterOutputB);
            }

            private void ImportBatch(BatchPassData data,RenderGraph graph,VirtualGeometryGpuPage page,VirtualGeometrySelectionBatch batch){
                data.Batch=batch;data.Page=page;data.Capacity=batch.Capacity;
                data.InstanceBuffer=this.ImportSurfaceBuffer(graph,batch.Instances);
                data.PageTable=this.ImportSurfaceBuffer(graph,page.PageTableBuffer);data.Requests=this.ImportSurfaceBuffer(graph,batch.FeedbackBuffer);
                data.CullingStatistics=this.ImportSurfaceBuffer(graph,batch.CullingStatisticsBuffer);data.Debug=this.ImportSurfaceBuffer(graph,batch.DebugBuffer);
                data.GroupLinks=this.ImportSurfaceBuffer(graph,page.GroupLinkBuffer);data.LevelNodes=this.ImportSurfaceBuffer(graph,page.LevelNodeBuffer);data.Chunks=this.ImportSurfaceBuffer(graph,page.ChunkBuffer);data.LevelStarts=page.LevelStarts;data.MaximumLevel=page.MaximumLevel;data.TopMinimumLevel=page.TopMinimumLevel;data.LevelStartBuffer=this.ImportSurfaceBuffer(graph,page.LevelStartBuffer);
                data.ClusterOutput=this.ImportSurfaceBuffer(graph,batch.ClusterOutputBuffer);data.ClusterOutputB=this.ImportSurfaceBuffer(graph,batch.ClusterOutputBBuffer);data.ClusterVisible=this.ImportSurfaceBuffer(graph,batch.ClusterVisibleBuffer);
                data.SourceIndices=this.ImportSurfaceBuffer(graph,page.IndexBuffer);data.Clusters=this.ImportSurfaceBuffer(graph,page.ClusterBuffer);data.Nodes=this.ImportSurfaceBuffer(graph,page.NodeBuffer);
                data.MaterialRanges=this.ImportSurfaceBuffer(graph,page.MaterialRangeBuffer);data.PageResidency=this.ImportSurfaceBuffer(graph,page.PageResidencyBuffer);
                data.VisibleIndices=this.ImportSurfaceBuffer(graph,batch.VisibleIndexBuffer);data.RefinementState=this.ImportSurfaceBuffer(graph,batch.RefinementStateBuffer);
                data.SelectionFlags=this.ImportSurfaceBuffer(graph,batch.SelectionFlagsBuffer);data.Arguments=this.ImportSurfaceBuffer(graph,batch.ArgumentsBuffer);
                data.RowState=this.ImportSurfaceBuffer(graph,batch.RowStateBuffer);data.Totals=this.ImportSurfaceBuffer(graph,batch.TotalsBuffer);
                data.Shader=this.selectionShader;data.ResetKernel=this.resetKernel;data.RefineKernel=this.refineKernel;data.RefineTopKernel=this.refineTopKernel;data.SelectKernel=this.selectKernel;
                data.ScanKernel=this.scanKernel;data.AssignKernel=this.assignKernel;data.FinalizeKernel=this.finalizeKernel;data.CopyKernel=this.copyKernel;data.CopyListKernel=this.copyListKernel;data.DeferredKernel=this.deferredKernel;
                data.IndexPacked=page.IndexPacked;data.PackedPool=page.PackedPool;
                data.VisibleList=this.ImportSurfaceBuffer(graph,batch.VisibleListBuffer);data.CopyArgs=this.ImportSurfaceBuffer(graph,batch.CopyArgsBuffer);data.VisibleListCapacity=batch.VisibleListCapacity;
                data.Streaming=page.IsStreaming?1:0;
                data.CanUseIndependentCut=page.CanUseIndependentCut;
                data.MaterialCount=page.MaterialCount;data.NodeCount=page.NodeCount;data.PageCount=page.PageCount;data.ClusterCount=batch.ClusterCount;
                data.RowCount=batch.RowCount;data.VisibleCapacity=batch.VisibleCapacity;
                data.AnyOcclusion=false;
                if(data.Instances.Length<data.Capacity){data.Instances=new VirtualGeometryInstanceData[data.Capacity];}
                for(int i=0;i<data.Capacity;i++){data.Instances[i].Flags=0;}
            }

            private static void FillInstance(ref VirtualGeometryInstanceData target,IVirtualGeometryDrawable instance,in VirtualGeometryDrawPlacement placed,Vector4[] cameraPlanes,bool occlusion){
                target.ObjectToWorld=placed.ObjectToCull;target.ViewProjection=placed.ViewProjection;
                if(placed.Planes!=null){
                    for(int i=0;i<6;i++){target.SetPlane(i,new Vector4(placed.Planes[i].normal.x,placed.Planes[i].normal.y,placed.Planes[i].normal.z,placed.Planes[i].distance));}
                }else{
                    for(int i=0;i<6;i++){target.SetPlane(i,cameraPlanes[i]);}
                }
                target.CameraPosition=placed.CameraPosition;target.MaximumScale=placed.MaximumScale;target.NearPlane=placed.NearPlane;
                target.TargetErrorPixels=instance.LodErrorThresholdPixels;target.Hysteresis=instance.LodHysteresis;
                uint flags=VirtualGeometryInstanceData.Active;
                if(instance.EnableFrustumCulling){flags|=VirtualGeometryInstanceData.Frustum;}
                if(occlusion){flags|=VirtualGeometryInstanceData.Occlusion;}
                flags|=((uint)instance.DebugView&15u)<<8;
                target.Flags=flags;
                target.VertexBase=(uint)placed.VertexBase;target.BoundsBase=(uint)placed.BoundsBase;
                target.BoundsPadding=placed.BoundsPadding;
            }

            // ビルド済みmesh(VirtualGeometryRenderer)ごとに、階層選択・描画・feedbackの項目を足す。passは呼び出し側がまとめて出す。
            // 同じ page を描く instance は 1 つの batch にまとめる(階層選択の項目は batch ごとに 1 つ)。
            private void CollectRenderers(RenderGraph graph,Vector4 screenSize,Vector4 hzbSize,Matrix4x4 viewProjection,Plane[] planes,
                float projectionScale,float nearPlane,int reversedZ,float textureYSign,Vector3 cameraPosition,UniversalLightData lightData,bool depthNormals){
                // 描く instance: MonoBehaviour の renderer と、供給元(地形など)が camera ごとに差し込む軽量な instance。
                // prepass の段(先行 depth・normals を書く構成)は、供給元の instance だけを、遮蔽の判定なしで、VG の深度の pass で描く(ビルド済み mesh は prepass を使う構成では Proxy へ戻す)。
                bool prepass=this.prepassStage;
                this.canonicalImports.Clear();
                List<IVirtualGeometryDrawable> candidates=this.drawableCandidates;candidates.Clear();
                IReadOnlyList<VirtualGeometryRenderer> renderers=VirtualGeometryRenderRegistry.Renderers;
                if(!prepass){for(int r=0;r<renderers.Count;r++){candidates.Add(renderers[r]);}}
                var providerView=new VirtualGeometryClusterView(this.camera,cameraPosition,planes,projectionScale,nearPlane,this.camera.orthographic,viewProjection);
                IReadOnlyList<IVirtualGeometryDrawableProvider> providers=VirtualGeometryDrawableProviders.All;
                using(ProviderMarker.Auto()){for(int p=0;p<providers.Count;p++){providers[p].CollectDrawables(this.camera,in providerView,candidates);}}
                this.meshFrameCount=0;this.indexedTerrainCount=0;
                if(candidates.Count==0){return;}
                int orthographic=0;if(this.camera.orthographic){orthographic=1;}
                var view=new VirtualGeometryClusterView(this.camera,cameraPosition,planes,projectionScale,nearPlane,this.camera.orthographic,viewProjection);
                using(GateMarker.Auto()){
                for(int rendererIndex=0;rendererIndex<candidates.Count;rendererIndex++){
                    IVirtualGeometryDrawable instance=candidates[rendererIndex];
                    if(!this.PassesGate(instance,planes,in view,out VirtualGeometryGpuPage page,out VirtualGeometryDrawPlacement placed)){continue;}
                    if(instance is IVirtualGeometryIndexedTerrain terrain){this.CollectIndexedTerrain(terrain,in placed,lightData,depthNormals);continue;}
                    bool paired=instance is IVirtualGeometryPairedDrawable;
                    if(paired&&!PairedMaterial(instance)){continue;}
                    if(prepass&&!paired){continue;}
                    if(paired&&!prepass&&this.pairedGraph.Surfaces.ContainsKey(page)){continue;}
                    // 共有index地形は専用cullを持つ。汎用mesh選択shaderの有無でprepassごと除外しない。
                    if(this.selectionShader==null){continue;}
                    MeshFrame frame=this.AcquireFrame(page);
                    page.LastDrawFrame=Time.frameCount;
                    frame.Instances.Add(instance);frame.Placed.Add(placed);
                }
                }
                if(!prepass){
                    foreach(var surface in this.pairedGraph.Surfaces.Values){
                        foreach(var frozen in surface){
                            if(!VirtualGeometryMaterials.TryResolvePairedSource(frozen.Material,true,frozen.PairedApproved,
                                VirtualGeometryMaterials.PairedRequirements.Depth|VirtualGeometryMaterials.PairedRequirements.Normals,out var passes,out _)){continue;}
                            if(this.drawCount==this.drawItems.Count){this.drawItems.Add(null);}
                            var item=frozen.Snapshot();item.Pass=passes.Forward;this.drawItems[this.drawCount++]=item;
                            this.pairedGraph.ForwardDraws++;
                        }
                    }
                }
                bool hzbAvailable=!prepass&&VirtualGeometryClusterShaders.Hzb!=null;
                using(PageMarker.Auto()){
                for(int frameIndex=0;frameIndex<this.meshFrameCount;frameIndex++){
                    MeshFrame frame=this.meshFrames[frameIndex];
                    VirtualGeometryGpuPage page=frame.Page;
                    BufferHandle vertices=this.ImportSurfaceBuffer(graph,page.VertexBuffer);
                    BufferHandle sharedPositions=page.VerticesShared?this.ImportSurfaceBuffer(graph,page.SharedPositionWords):default;
                    // 符号化したまま置いた pool は、頂点と index が同じ buffer(1 回だけ import する)。
                    BufferHandle sourceIndices=page.PackedPool?vertices:this.ImportSurfaceBuffer(graph,page.IndexBuffer);
                    VirtualGeometrySelectionBatch batch=null;BatchPassData data=null;
                    if(page.HasHierarchy){
                        batch=page.GetBatch(this.camera,false);
                        if(frame.Slots.Length<frame.Instances.Count){frame.Slots=new int[Mathf.NextPowerOfTwo(frame.Instances.Count)];}
                        batch.AssignSlots(frame.Instances,frame.Slots);
                        bool anyDebug=false;
                        for(int i=0;i<frame.Instances.Count;i++){VirtualGeometryDebugView debug=frame.Instances[i].DebugView;if(debug>=VirtualGeometryDebugView.Clusters&&debug<=VirtualGeometryDebugView.ResidentPages){anyDebug=true;}}
                        batch.SetDebug(anyDebug);
                        data=this.AcquireBatch();
                        this.ImportBatch(data,graph,page,batch);
                        if(frame.Instances.Count>0&&frame.Instances[0] is IVirtualGeometryPairedDrawable){this.pairedGraph.Selections++;}
                        data.ScreenSize=screenSize;data.HzbSize=hzbSize;data.ReversedZ=reversedZ;data.TextureYSign=textureYSign;
                        data.ProjectionScale=projectionScale;data.Orthographic=orthographic;
                        data.RequestCapacity=page.RequestCapacity;
                        for(int i=0;i<frame.Instances.Count;i++){
                            IVirtualGeometryDrawable instance=frame.Instances[i];VirtualGeometryDrawPlacement placed=frame.Placed[i];
                            bool occlusion=!(instance is IVirtualGeometryPairedDrawable)&&instance.EnableOcclusionCulling&&placed.OcclusionAllowed&&hzbAvailable;
                            if(occlusion){data.AnyOcclusion=true;}
                            FillInstance(ref data.Instances[frame.Slots[i]],instance,in placed,this.planeVectors,occlusion);
                        }
                    }
                    BufferHandle drawIndices=sourceIndices;BufferHandle arguments;
                    BufferHandle debugHandle;
                    // 同じ buffer を別の handle で import し直すと RenderGraph が別の resource として扱い、選択の書き込みと描画の読み取りの依存を見失う。batch の handle をそのまま使う。
                    if(batch!=null){drawIndices=data.VisibleIndices;arguments=data.Arguments;debugHandle=data.Debug;}
                    else{arguments=this.ImportSurfaceBuffer(graph,page.ArgumentsBuffer);debugHandle=this.ImportSurfaceBuffer(graph,page.LegacyDebugBuffer);}
                    for(int i=0;i<frame.Instances.Count;i++){
                        IVirtualGeometryDrawable instance=frame.Instances[i];VirtualGeometryDrawPlacement placed=frame.Placed[i];
                        int layer=instance.Layer;
                        if(!this.lightingByLayer.TryGetValue(layer,out PerObjectLighting lighting)){
                            lighting=CollectLights(lightData,layer);this.lightingByLayer.Add(layer,lighting);
                        }
                        Matrix4x4 objectToWorld=placed.ObjectToWorld;
                        int slot=batch!=null?frame.Slots[i]:0;
                        bool twoPhase=batch!=null&&(data.Instances[slot].Flags&VirtualGeometryInstanceData.Occlusion)!=0;
                        for(int materialSlot=0;materialSlot<page.MaterialCount;materialSlot++){
                            if(!instance.TryResolveDrawMaterial(materialSlot,out Material drawMaterial,out int drawPass)){continue;}
                            if(prepass){drawPass=depthNormals?drawMaterial.FindPass(VirtualGeometryMaterials.DepthNormalsPassName):drawMaterial.FindPass(VirtualGeometryMaterials.DepthOnlyPassName);if(drawPass<0){continue;}}
                            DrawData item=this.AcquireDraw();
                            item.Owner=page;item.Page=page;item.Selection=batch;item.Properties=placed.Properties;
                            instance.MarkVirtualDrawn();
                            item.Material=drawMaterial;item.Motion=instance is IVirtualGeometryMotionDrawable;item.PairedApproved=(instance as IVirtualGeometryPairedDrawable)?.ApprovedShader;item.Pass=drawPass;item.Lighting=lighting;
                            item.Debug=debugHandle;
                            item.Vertices=vertices;item.Indices=drawIndices;item.Arguments=arguments;
                            item.Compressed=page.VerticesCompressed;item.VertexMinimum=page.VertexMinimum;item.VertexExtent=page.VertexExtent;item.VertexUv=page.VertexUv;
                            item.Shared=page.VerticesShared;item.SharedPositions=sharedPositions;
                            item.Anchored=page.VerticesAnchored;item.CanonicalPositions=default;
                            if(item.Anchored&&!this.canonicalImports.TryGetValue(placed.CanonicalPositions,out item.CanonicalPositions)){item.CanonicalPositions=this.ImportSurfaceBuffer(graph,placed.CanonicalPositions);this.canonicalImports.Add(placed.CanonicalPositions,item.CanonicalPositions);}
                            item.Packed=page.PackedPool&&data!=null;if(item.Packed){item.Clusters=data.Clusters;item.PageTable=data.PageTable;}
                            if(placed.VertexScale!=Vector3.zero){
                                Vector3 scale=placed.VertexScale;
                                item.VertexMinimum=Vector3.Scale(page.VertexMinimum,scale);item.VertexExtent=Vector3.Scale(page.VertexExtent,scale);
                            }
                            item.ObjectToWorld=objectToWorld;item.InvertCulling=objectToWorld.determinant<0;
                            int row=slot*page.MaterialCount+materialSlot;
                            item.ArgumentsOffset=row*4*sizeof(uint);
                            if(prepass&&instance is IVirtualGeometryPairedDrawable){
                                if(!this.pairedGraph.Surfaces.TryGetValue(page,out var surfaces)){surfaces=new List<DrawData>();this.pairedGraph.Surfaces.Add(page,surfaces);}
                                surfaces.Add(item.Snapshot());
                                this.pairedGraph.PrepassDraws++;
                            }
                            if(twoPhase){
                                // 2 パス目の描画(1 パス目の描画のあと、今フレームの深度から作った HZB で見えると判った cluster)。同じ material・Properties・光源で、引数の行だけ違う。
                                DrawData later=this.AcquireDeferredDraw();
                                later.Owner=item.Owner;later.Page=item.Page;later.Selection=item.Selection;later.Properties=item.Properties;later.Material=item.Material;later.Pass=item.Pass;later.Lighting=item.Lighting;
                                later.Debug=item.Debug;later.Vertices=item.Vertices;later.Indices=item.Indices;later.Arguments=item.Arguments;later.ObjectToWorld=item.ObjectToWorld;later.InvertCulling=item.InvertCulling;
                                later.Compressed=item.Compressed;later.VertexMinimum=item.VertexMinimum;later.VertexExtent=item.VertexExtent;later.VertexUv=item.VertexUv;later.Packed=item.Packed;later.Clusters=item.Clusters;later.PageTable=item.PageTable;
                                later.Shared=item.Shared;later.SharedPositions=item.SharedPositions;later.Anchored=item.Anchored;later.CanonicalPositions=item.CanonicalPositions;
                                later.ArgumentsOffset=(batch.RowCount+row)*4*sizeof(uint);
                            }
                        }
                    }
                    // 全pageが常駐済み、またはcameraが静止して要求がない間はfeedbackのreadbackを出さない(間引きの規則はShouldRequestFeedback)。
                    if(!prepass&&page.IsStreaming&&batch!=null&&!page.StreamingController.IsFullyResident){
                        VirtualGeometryStreamingStatistics streaming=page.StreamingController.Statistics;
                        if(batch.ShouldRequestFeedback(frameIndex,streaming.Queued+streaming.Loading+streaming.Uploading>0)){
                            FeedbackPassData feedback=this.AcquireFeedback();
                            feedback.Page=page;feedback.Selection=batch;
                        }
                    }
                }
                }
            }

            // 階層選択の passを、項目 [first,last) について、一定数ずつ 1 passにまとめて出す(状態の初期化 → 細分化・cull・領域の割り当て・コピー)。
            private void EmitBatchPasses(RenderGraph graph,int first,int last){
                for(int start=first;start<last;start+=PassBatchSize){
                    int end=Mathf.Min(last,start+PassBatchSize);
                    using(IComputeRenderGraphBuilder builder=graph.AddComputePass<BatchPassBatch>("Virtual Geometry Select Reset",out BatchPassBatch batch,VirtualGeometryDiagnostics.SelectReset)){
                        batch.Items=this.batchItems;batch.Start=start;batch.End=end;
                        for(int i=start;i<end;i++){
                            BatchPassData item=this.batchItems[i];
                            builder.UseBuffer(item.InstanceBuffer,AccessFlags.Write);
                            builder.UseBuffer(item.Requests,AccessFlags.ReadWrite);builder.UseBuffer(item.CullingStatistics,AccessFlags.ReadWrite);builder.UseBuffer(item.Totals,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.SelectionFlags,AccessFlags.Write);builder.UseBuffer(item.Arguments,AccessFlags.Write);
                            builder.UseBuffer(item.RefinementState,AccessFlags.ReadWrite);builder.UseBuffer(item.ClusterOutput,AccessFlags.Write);builder.UseBuffer(item.ClusterOutputB,AccessFlags.Write);
                        }
                        builder.SetRenderFunc(static(BatchPassBatch input,ComputeGraphContext context)=>{
                            for(int i=input.Start;i<input.End;i++){ExecuteBatchReset(input.Items[i],context);}
                        });
                    }
                }
                for(int start=first;start<last;start+=PassBatchSize){
                    int end=Mathf.Min(last,start+PassBatchSize);
                    this.declaredPages.Clear();
                    using(IComputeRenderGraphBuilder builder=graph.AddComputePass<BatchPassBatch>("Virtual Geometry Select and Cull",out BatchPassBatch batch,VirtualGeometryDiagnostics.Select)){
                        batch.Items=this.batchItems;batch.Start=start;batch.End=end;
                        for(int i=start;i<end;i++){
                            BatchPassData item=this.batchItems[i];
                            if(this.declaredPages.Add(item.Page)){
                                builder.UseBuffer(item.PageTable,AccessFlags.Read);builder.UseBuffer(item.SourceIndices,AccessFlags.Read);builder.UseBuffer(item.Clusters,AccessFlags.Read);
                                builder.UseBuffer(item.Nodes,AccessFlags.Read);builder.UseBuffer(item.GroupLinks,AccessFlags.Read);builder.UseBuffer(item.LevelNodes,AccessFlags.Read);builder.UseBuffer(item.Chunks,AccessFlags.Read);builder.UseBuffer(item.LevelStartBuffer,AccessFlags.Read);builder.UseBuffer(item.MaterialRanges,AccessFlags.Read);builder.UseBuffer(item.PageResidency,AccessFlags.Read);
                            }
                            // 以下はpage×cameraごとの選択状態で、項目ごとに別のbuffer。
                            builder.UseBuffer(item.InstanceBuffer,AccessFlags.Read);builder.UseBuffer(item.RowState,AccessFlags.ReadWrite);builder.UseBuffer(item.Totals,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.Requests,AccessFlags.ReadWrite);builder.UseBuffer(item.Debug,AccessFlags.Write);builder.UseBuffer(item.CullingStatistics,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.VisibleIndices,AccessFlags.Write);builder.UseBuffer(item.RefinementState,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.SelectionFlags,AccessFlags.Write);builder.UseBuffer(item.Arguments,AccessFlags.ReadWrite);builder.UseBuffer(item.ClusterOutput,AccessFlags.ReadWrite);builder.UseBuffer(item.ClusterVisible,AccessFlags.Read);
                            builder.UseBuffer(item.VisibleList,AccessFlags.ReadWrite);builder.UseBuffer(item.CopyArgs,AccessFlags.ReadWrite);
                        }
                        builder.SetRenderFunc(static(BatchPassBatch input,ComputeGraphContext context)=>{
                            for(int i=input.Start;i<input.End;i++){ExecuteBatchSelect(input.Items[i],context);}
                        });
                    }
                }
            }

            // 2 パス目の判定の pass(遮蔽の判定をする項目だけ)。
            private void EmitDeferredPasses(RenderGraph graph,TextureHandle hzb){
                for(int start=0;start<this.batchCount;start+=PassBatchSize){
                    int end=Mathf.Min(this.batchCount,start+PassBatchSize);
                    this.declaredPages.Clear();
                    using(IComputeRenderGraphBuilder builder=graph.AddComputePass<BatchPassBatch>("Virtual Geometry Select (visible after HZB)",out BatchPassBatch batch,VirtualGeometryDiagnostics.SelectDeferred)){
                        batch.Items=this.batchItems;batch.Start=start;batch.End=end;
                        builder.UseTexture(hzb,AccessFlags.Read);
                        for(int i=start;i<end;i++){
                            BatchPassData item=this.batchItems[i];
                            if(!item.AnyOcclusion){continue;}
                            item.Hzb=hzb;
                            if(this.declaredPages.Add(item.Page)){
                                builder.UseBuffer(item.Clusters,AccessFlags.Read);builder.UseBuffer(item.SourceIndices,AccessFlags.Read);builder.UseBuffer(item.PageTable,AccessFlags.Read);
                            }
                            builder.UseBuffer(item.InstanceBuffer,AccessFlags.Read);builder.UseBuffer(item.RowState,AccessFlags.ReadWrite);builder.UseBuffer(item.Totals,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.ClusterOutput,AccessFlags.Read);builder.UseBuffer(item.ClusterOutputB,AccessFlags.ReadWrite);builder.UseBuffer(item.ClusterVisible,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.Arguments,AccessFlags.ReadWrite);builder.UseBuffer(item.CullingStatistics,AccessFlags.ReadWrite);
                            builder.UseBuffer(item.VisibleIndices,AccessFlags.ReadWrite);builder.UseBuffer(item.Debug,AccessFlags.Write);
                            builder.UseBuffer(item.VisibleList,AccessFlags.ReadWrite);builder.UseBuffer(item.CopyArgs,AccessFlags.ReadWrite);
                        }
                        builder.SetRenderFunc(static(BatchPassBatch input,ComputeGraphContext context)=>{
                            for(int i=input.Start;i<input.End;i++){
                                if(input.Items[i].AnyOcclusion){ExecuteBatchDeferred(input.Items[i],context);}
                            }
                        });
                    }
                }
            }
        }
    }
}
