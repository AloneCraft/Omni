// 計測専用の試作(R6・R7)。scripting define OMNI_VG_PROTOTYPES があるときだけ組み込む(製品の描画には使わない)。
// compute は Development の Resources(VirtualGeometryPrototypes)にあり、配布物には入らない。結果と判断は DevelopmentDocs/Plans/VirtualGeometryRemainingWork.md。
#if OMNI_VG_PROTOTYPES
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace VirtualizedGeometry{
    // 試作(R7): 階層選択が詰めた可視 index の三角形のうち、画面上で小さいものを compute でソフトウェアラスタし、ハードウェアの描画と GPU 時間を比べる。
    // 計測専用(VirtualGeometryMeasurement.SoftwareRasterEnabled が true のときだけ、不透明の段の最後に出る)。画面には何も書かず、material も評価しない。
    // 対象は圧縮した頂点を持つビルド済み mesh で、32 bit の atomic だけを使う(WebGPU にも置ける形。64 bit atomic は使わない)。
    public sealed partial class VirtualGeometryRenderFeature{
        private static class SoftwareRasterResources{
            public static ComputeShader Compute;
            public static int ClearKernel,DispatchKernel,DepthKernel,IdsKernel,ResolveKernel;
            public static GraphicsBuffer Depth,Ids,Statistics,Dispatch,Color,Vis;
            public static ComputeShader Compute64;
            public static int Clear64Kernel,Raster64Kernel;
            public static int PixelCount;
            public const int MaximumItems=16;
            public const uint TrianglesPerGroup=64;
            public static readonly int SwInstances=PropertyId("_SwInstances"),SwVertices=PropertyId("_SwVertices"),SwIndices=PropertyId("_SwIndices"),SwArguments=PropertyId("_SwArguments");
            public static readonly int SwVis=PropertyId("_SwVis"),SwClusters=PropertyId("_SwClusters"),SwClusterOutput=PropertyId("_SwClusterOutput"),SwVisibleList=PropertyId("_SwVisibleList"),SwTotals=PropertyId("_SwTotals");
            public static readonly int ClusterCountId=PropertyId("_SwClusterCount"),ListCapacity=PropertyId("_SwListCapacity"),Phase=PropertyId("_SwPhase");
            public static readonly int SwColor=PropertyId("_SwColor"),SwDepth=PropertyId("_SwDepth"),SwIds=PropertyId("_SwIds"),SwStatistics=PropertyId("_SwStatistics"),SwDispatch=PropertyId("_SwDispatch");
            public static readonly int VertexWords=PropertyId("_SwVertexWords"),PositionMin=PropertyId("_SwPositionMin"),PositionExtent=PropertyId("_SwPositionExtent"),ScreenSize=PropertyId("_SwScreenSize");
            public static readonly int RowCount=PropertyId("_SwRowCount"),MaterialCount=PropertyId("_SwMaterialCount"),ReversedZ=PropertyId("_SwReversedZ");
            public static readonly int MaximumBox=PropertyId("_SwMaximumBox"),PixelCountId=PropertyId("_SwPixelCount"),TrianglesPerGroupId=PropertyId("_SwTrianglesPerGroup"),DispatchOffset=PropertyId("_SwDispatchOffset");
            private static int PropertyId(string name){return UnityEngine.Shader.PropertyToID(name);}

            public static bool Ensure(int width,int height){
                if(Compute==null){
                    Compute=Resources.Load<ComputeShader>("VirtualGeometryPrototypes/VirtualGeometrySoftwareRaster");
                    if(Compute==null){return false;}
                    ClearKernel=Compute.FindKernel("Clear");DispatchKernel=Compute.FindKernel("ComputeDispatch");DepthKernel=Compute.FindKernel("RasterDepth");IdsKernel=Compute.FindKernel("RasterIds");ResolveKernel=Compute.FindKernel("Resolve");
                }
                int pixels=Mathf.Max(1,width*height);
                if(VirtualGeometryMeasurement.SoftwareRasterClusterMode!=0){
                    if(Compute64==null){
                        Compute64=Resources.Load<ComputeShader>("VirtualGeometryPrototypes/VirtualGeometrySoftwareRaster64");
                        if(Compute64==null){return false;}
                        Clear64Kernel=Compute64.FindKernel("ClearVis");Raster64Kernel=Compute64.FindKernel("RasterClusters");
                    }
                    if(Vis==null||Vis.count!=pixels){Vis?.Dispose();Vis=new GraphicsBuffer(GraphicsBuffer.Target.Structured,pixels,sizeof(ulong));}
                }
                if(Depth==null||PixelCount!=pixels){
                    Depth?.Dispose();Ids?.Dispose();Color?.Dispose();
                    Depth=new GraphicsBuffer(GraphicsBuffer.Target.Structured,pixels,sizeof(uint));
                    Ids=new GraphicsBuffer(GraphicsBuffer.Target.Structured,pixels,sizeof(uint));
                    Color=new GraphicsBuffer(GraphicsBuffer.Target.Structured,pixels,sizeof(uint));
                    PixelCount=pixels;
                }
                if(Statistics==null){
                    Statistics=new GraphicsBuffer(GraphicsBuffer.Target.Structured,4,sizeof(uint));
                    Dispatch=new GraphicsBuffer(GraphicsBuffer.Target.Raw|GraphicsBuffer.Target.IndirectArguments,MaximumItems*4,sizeof(uint));
                }
                return true;
            }

            [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
            private static void ResetStatics(){Vis?.Dispose();Depth?.Dispose();Ids?.Dispose();Color?.Dispose();Statistics?.Dispose();Dispatch?.Dispose();Compute64=null;Vis=null;Compute=null;Depth=null;Ids=null;Color=null;Statistics=null;Dispatch=null;PixelCount=0;}
        }

        private sealed partial class DrawPass{
            private sealed class SoftwareRasterPassData{
                public List<BatchPassData> Items;public int Start,End;
                public Vector4 ScreenSize;public int ReversedZ;public bool Capture,Resolve;public int ClusterMode;
            }

            // 不透明の描画の後に、階層選択を使うビルド済み mesh の項目 [0,batchCount) をソフトウェアラスタする。計測が無効・非対応のときは何も出さない。
            private void EmitSoftwareRaster(RenderGraph graph){
                if(!VirtualGeometryMeasurement.SoftwareRasterEnabled||this.prepassStage||this.shadowStage||this.batchCount==0){return;}
                int count=Mathf.Min(this.batchCount,SoftwareRasterResources.MaximumItems);
                BatchPassData first=this.batchItems[0];
                int width=Mathf.Max(1,Mathf.RoundToInt(first.ScreenSize.x)),height=Mathf.Max(1,Mathf.RoundToInt(first.ScreenSize.y));
                if(!SoftwareRasterResources.Ensure(width,height)){return;}
                using(IUnsafeRenderGraphBuilder builder=graph.AddUnsafePass<SoftwareRasterPassData>("Virtual Geometry Software Raster",out SoftwareRasterPassData data,VirtualGeometryDiagnostics.SoftwareRaster)){
                    data.Items=this.batchItems;data.Start=0;data.End=count;data.ScreenSize=first.ScreenSize;data.ReversedZ=first.ReversedZ;
                    data.Resolve=VirtualGeometryMeasurement.SoftwareRasterResolve;data.Capture=VirtualGeometryMeasurement.SoftwareRasterCaptureRequested;VirtualGeometryMeasurement.SoftwareRasterCaptureRequested=false;
                    data.ClusterMode=VirtualGeometryMeasurement.SoftwareRasterClusterMode;
                    for(int i=0;i<count;i++){
                        BatchPassData item=this.batchItems[i];
                        builder.UseBuffer(item.InstanceBuffer,AccessFlags.Read);builder.UseBuffer(item.VisibleIndices,AccessFlags.Read);builder.UseBuffer(item.Arguments,AccessFlags.Read);
                        if(data.ClusterMode!=0){
                            builder.UseBuffer(item.VisibleList,AccessFlags.Read);builder.UseBuffer(item.Totals,AccessFlags.Read);builder.UseBuffer(item.CopyArgs,AccessFlags.Read);
                            builder.UseBuffer(item.ClusterOutput,AccessFlags.Read);builder.UseBuffer(item.ClusterOutputB,AccessFlags.Read);builder.UseBuffer(item.Clusters,AccessFlags.Read);
                        }
                    }
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static(SoftwareRasterPassData input,UnsafeGraphContext context)=>ExecuteSoftwareRaster(input,context));
                }
            }

            // Nanite 方式: 画素の消去 → 一覧の cluster ごとに 1 group で、小さい三角形を 64 bit の atomic max で書く(1 パス目と 2 パス目の一覧)。
            private static void ExecuteSoftwareRasterCluster(SoftwareRasterPassData input,UnsafeGraphContext context){
                ComputeShader shader=SoftwareRasterResources.Compute64;UnsafeCommandBuffer cmd=context.cmd;
                int width=Mathf.RoundToInt(input.ScreenSize.x),height=Mathf.RoundToInt(input.ScreenSize.y);
                int pixels=SoftwareRasterResources.PixelCount;
                if(width*height!=pixels){return;}
                int clear=SoftwareRasterResources.Clear64Kernel,raster=SoftwareRasterResources.Raster64Kernel;
                cmd.SetComputeIntParam(shader,SoftwareRasterResources.PixelCountId,pixels);
                cmd.SetComputeBufferParam(shader,clear,SoftwareRasterResources.SwVis,SoftwareRasterResources.Vis);
                cmd.SetComputeBufferParam(shader,clear,SoftwareRasterResources.SwStatistics,SoftwareRasterResources.Statistics);
                int groups=(pixels+63)/64;
                cmd.DispatchCompute(shader,clear,Mathf.Min(groups,65535),(groups+65534)/65535,1);
                if(input.ClusterMode==1){
                    cmd.SetComputeVectorParam(shader,SoftwareRasterResources.ScreenSize,input.ScreenSize);
                    cmd.SetComputeIntParam(shader,SoftwareRasterResources.ReversedZ,input.ReversedZ);
                    cmd.SetComputeIntParam(shader,SoftwareRasterResources.MaximumBox,VirtualGeometryMeasurement.SoftwareRasterMaximumBox);
                    for(int i=input.Start;i<input.End;i++){
                        BatchPassData item=input.Items[i];
                        if(!item.Page.VerticesCompressed||item.Page.PackedPool){continue;}
                        VirtualGeometryGpuPage page=item.Page;
                        cmd.SetComputeBufferParam(shader,raster,SoftwareRasterResources.SwInstances,(GraphicsBuffer)item.InstanceBuffer);
                        cmd.SetComputeBufferParam(shader,raster,SoftwareRasterResources.SwVertices,page.VertexBuffer);
                        cmd.SetComputeBufferParam(shader,raster,SoftwareRasterResources.SwIndices,(GraphicsBuffer)item.VisibleIndices);
                        cmd.SetComputeBufferParam(shader,raster,SoftwareRasterResources.SwClusters,(GraphicsBuffer)item.Clusters);
                        cmd.SetComputeBufferParam(shader,raster,SoftwareRasterResources.SwVisibleList,(GraphicsBuffer)item.VisibleList);
                        cmd.SetComputeBufferParam(shader,raster,SoftwareRasterResources.SwTotals,(GraphicsBuffer)item.Totals);
                        cmd.SetComputeBufferParam(shader,raster,SoftwareRasterResources.SwVis,SoftwareRasterResources.Vis);
                        cmd.SetComputeBufferParam(shader,raster,SoftwareRasterResources.SwStatistics,SoftwareRasterResources.Statistics);
                        cmd.SetComputeIntParam(shader,SoftwareRasterResources.VertexWords,page.VertexWords);
                        cmd.SetComputeVectorParam(shader,SoftwareRasterResources.PositionMin,page.VertexMinimum);
                        cmd.SetComputeVectorParam(shader,SoftwareRasterResources.PositionExtent,page.VertexExtent);
                        cmd.SetComputeIntParam(shader,SoftwareRasterResources.ClusterCountId,item.ClusterCount);
                        cmd.SetComputeIntParam(shader,SoftwareRasterResources.ListCapacity,item.VisibleListCapacity);
                        for(int phase=0;phase<2;phase++){
                            // 1 パス目の cluster は ClusterOutput、2 パス目は ClusterOutputB に出力位置がある。
                            cmd.SetComputeBufferParam(shader,raster,SoftwareRasterResources.SwClusterOutput,(GraphicsBuffer)(phase==0?item.ClusterOutput:item.ClusterOutputB));
                            cmd.SetComputeIntParam(shader,SoftwareRasterResources.Phase,phase);
                            cmd.DispatchCompute(shader,raster,(GraphicsBuffer)item.CopyArgs,(uint)(phase*16));
                        }
                    }
                }
                cmd.RequestAsyncReadback(SoftwareRasterResources.Statistics,request=>{
                    if(request.hasError){return;}
                    var data=request.GetData<uint>();
                    for(int i=0;i<4&&i<data.Length;i++){VirtualGeometryMeasurement.SoftwareRasterStatistics[i]=data[i];}
                });
                if(input.Capture){
                    cmd.RequestAsyncReadback(SoftwareRasterResources.Vis,request=>{
                        if(request.hasError){return;}
                        var data=request.GetData<uint>();
                        // 64 bit の下位 32 bit が三角形番号(0 は空)。画像へ使う Ids の形に写す。
                        var copy=new uint[data.Length/2];int covered=0;
                        for(int i=0;i<copy.Length;i++){copy[i]=data[i*2];if(copy[i]!=0){covered++;}}
                        VirtualGeometryMeasurement.SoftwareRasterIds=copy;VirtualGeometryMeasurement.SoftwareRasterCoveredPixels=covered;
                        VirtualGeometryMeasurement.SoftwareRasterWidth=width;VirtualGeometryMeasurement.SoftwareRasterHeight=height;
                    });
                }
            }

            private static void ExecuteSoftwareRaster(SoftwareRasterPassData input,UnsafeGraphContext context){
                if(input.ClusterMode!=0){ExecuteSoftwareRasterCluster(input,context);return;}
                ComputeShader shader=SoftwareRasterResources.Compute;UnsafeCommandBuffer cmd=context.cmd;
                int width=Mathf.RoundToInt(input.ScreenSize.x),height=Mathf.RoundToInt(input.ScreenSize.y);
                int pixels=SoftwareRasterResources.PixelCount;
                // 覆う画素のバッファの大きさが screen と食い違う frame は何もしない(次の frame で作り直される)。
                if(width*height!=pixels){return;}
                cmd.SetComputeVectorParam(shader,SoftwareRasterResources.ScreenSize,input.ScreenSize);
                cmd.SetComputeIntParam(shader,SoftwareRasterResources.ReversedZ,input.ReversedZ);
                cmd.SetComputeIntParam(shader,SoftwareRasterResources.MaximumBox,16);
                cmd.SetComputeIntParam(shader,SoftwareRasterResources.PixelCountId,pixels);
                cmd.SetComputeIntParam(shader,SoftwareRasterResources.TrianglesPerGroupId,(int)SoftwareRasterResources.TrianglesPerGroup);
                cmd.SetComputeBufferParam(shader,SoftwareRasterResources.ClearKernel,SoftwareRasterResources.SwDepth,SoftwareRasterResources.Depth);
                cmd.SetComputeBufferParam(shader,SoftwareRasterResources.ClearKernel,SoftwareRasterResources.SwIds,SoftwareRasterResources.Ids);
                cmd.SetComputeBufferParam(shader,SoftwareRasterResources.ClearKernel,SoftwareRasterResources.SwStatistics,SoftwareRasterResources.Statistics);
                int groups=(pixels+63)/64;
                cmd.DispatchCompute(shader,SoftwareRasterResources.ClearKernel,Mathf.Min(groups,65535),(groups+65534)/65535,1);
                // 項目ごとの dispatch の大きさを、引数の行の三角形数の最大から決める。
                for(int i=input.Start;i<input.End;i++){
                    BatchPassData item=input.Items[i];
                    if(!item.Page.VerticesCompressed||item.Page.PackedPool){continue;}
                    BindItem(shader,cmd,SoftwareRasterResources.DispatchKernel,item);
                    cmd.SetComputeIntParam(shader,SoftwareRasterResources.DispatchOffset,i*16);
                    cmd.DispatchCompute(shader,SoftwareRasterResources.DispatchKernel,1,1,1);
                }
                // 深度の最大 → 深度が一致した三角形の番号。深度を全項目で取り終えてから番号を書く。
                for(int kernelIndex=0;kernelIndex<2;kernelIndex++){
                    int kernel=kernelIndex==0?SoftwareRasterResources.DepthKernel:SoftwareRasterResources.IdsKernel;
                    for(int i=input.Start;i<input.End;i++){
                        BatchPassData item=input.Items[i];
                        if(!item.Page.VerticesCompressed||item.Page.PackedPool){continue;}
                        BindItem(shader,cmd,kernel,item);
                        cmd.DispatchCompute(shader,kernel,SoftwareRasterResources.Dispatch,(uint)(i*16));
                    }
                }
                if(input.Resolve){
                    BatchPassData item=input.Items[input.Start];
                    if(item.Page.VerticesCompressed&&!item.Page.PackedPool){
                        int resolveKernel=SoftwareRasterResources.ResolveKernel;
                        BindItem(shader,cmd,resolveKernel,item);
                        cmd.SetComputeBufferParam(shader,resolveKernel,SoftwareRasterResources.SwColor,SoftwareRasterResources.Color);
                        cmd.DispatchCompute(shader,resolveKernel,(width+7)/8,(height+7)/8,1);
                    }
                }
                cmd.RequestAsyncReadback(SoftwareRasterResources.Statistics,request=>{
                    if(request.hasError){return;}
                    var data=request.GetData<uint>();
                    for(int i=0;i<4&&i<data.Length;i++){VirtualGeometryMeasurement.SoftwareRasterStatistics[i]=data[i];}
                });
                if(input.Capture&&input.Resolve){
                    cmd.RequestAsyncReadback(SoftwareRasterResources.Color,request=>{
                        if(request.hasError){return;}
                        var data=request.GetData<uint>();
                        var copy=new uint[data.Length];data.CopyTo(copy);
                        VirtualGeometryMeasurement.SoftwareRasterColors=copy;
                    });
                }
                if(input.Capture){
                    cmd.RequestAsyncReadback(SoftwareRasterResources.Ids,request=>{
                        if(request.hasError){return;}
                        var data=request.GetData<uint>();
                        var copy=new uint[data.Length];data.CopyTo(copy);
                        int covered=0;for(int i=0;i<copy.Length;i++){if(copy[i]!=0){covered++;}}
                        VirtualGeometryMeasurement.SoftwareRasterIds=copy;VirtualGeometryMeasurement.SoftwareRasterCoveredPixels=covered;
                        VirtualGeometryMeasurement.SoftwareRasterWidth=width;VirtualGeometryMeasurement.SoftwareRasterHeight=height;
                    });
                }
            }

            private static void BindItem(ComputeShader shader,UnsafeCommandBuffer cmd,int kernel,BatchPassData item){
                VirtualGeometryGpuPage page=item.Page;
                cmd.SetComputeBufferParam(shader,kernel,SoftwareRasterResources.SwInstances,(GraphicsBuffer)item.InstanceBuffer);
                cmd.SetComputeBufferParam(shader,kernel,SoftwareRasterResources.SwVertices,page.VertexBuffer);
                cmd.SetComputeBufferParam(shader,kernel,SoftwareRasterResources.SwIndices,(GraphicsBuffer)item.VisibleIndices);
                cmd.SetComputeBufferParam(shader,kernel,SoftwareRasterResources.SwArguments,(GraphicsBuffer)item.Arguments);
                cmd.SetComputeBufferParam(shader,kernel,SoftwareRasterResources.SwDepth,SoftwareRasterResources.Depth);
                cmd.SetComputeBufferParam(shader,kernel,SoftwareRasterResources.SwIds,SoftwareRasterResources.Ids);
                cmd.SetComputeBufferParam(shader,kernel,SoftwareRasterResources.SwStatistics,SoftwareRasterResources.Statistics);
                cmd.SetComputeBufferParam(shader,kernel,SoftwareRasterResources.SwDispatch,SoftwareRasterResources.Dispatch);
                cmd.SetComputeIntParam(shader,SoftwareRasterResources.VertexWords,page.VertexWords);
                        cmd.SetComputeVectorParam(shader,SoftwareRasterResources.PositionMin,page.VertexMinimum);
                cmd.SetComputeVectorParam(shader,SoftwareRasterResources.PositionExtent,page.VertexExtent);
                cmd.SetComputeIntParam(shader,SoftwareRasterResources.RowCount,item.RowCount);
                cmd.SetComputeIntParam(shader,SoftwareRasterResources.MaterialCount,item.MaterialCount);
            }
        }
    }
}
#endif
