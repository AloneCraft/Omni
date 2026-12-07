using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.TestTools;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetGpuViewLifetimeTests{
        private static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        private static void RequireGpu(){if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Native GPU view lifetime unavailable");}}
        private static PlanetIndexedBatch Batch(){RequireGpu();return new PlanetIndexedBatch(8,128,16,128L*1024*1024);}
        private static GraphicsBuffer[] Buffers(PlanetIndexedBatch b)=>new[]{b.GridIndices,b.SkirtIndices,b.SelectedSlots,b.CellRecords,b.VisibleClusters,b.Arguments,b.DummyTerrainWords,b.DummyTerrainStorage};
        [Test] public void BatchRetireKeepsEveryBufferAndRejectsInputReplacementUntilLastReader(){
            var b=Batch();IDisposable a=null,c=null;
            try{
                b.Upload(new[]{3},1,new PlanetClusterRecord[128]);var buffers=Buffers(b);a=b.RetainBuffers();c=b.RetainBuffers();
                Assert.Throws<InvalidOperationException>(()=>b.Upload(Array.Empty<int>(),0,new PlanetClusterRecord[128]));Assert.That(b.SelectedCount,Is.EqualTo(1));b.Dispose();Assert.Throws<ObjectDisposedException>(()=>b.RetainBuffers());
                a.Dispose();a.Dispose();foreach(var buffer in buffers){Assert.That(buffer.IsValid(),Is.True);}c.Dispose();foreach(var buffer in buffers){Assert.That(buffer.IsValid(),Is.False);}
            }finally{c?.Dispose();a?.Dispose();b.Dispose();}
        }
        [Test] public void ViewOwnershipRejectsDuplicateOrBatchOwnedInputsWithoutTakingThem(){
            var b=Batch();var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,4,4);
            try{
                Assert.Throws<ArgumentException>(()=>new PlanetGpuViewResources(b,input,input));Assert.Throws<ArgumentException>(()=>new PlanetGpuViewResources(b,b.Arguments));Assert.That(input.IsValid(),Is.True);Assert.That(b.Arguments.IsValid(),Is.True);
            }finally{input.Dispose();b.Dispose();}
        }
        [UnityTest] public IEnumerator DiagnosticAndViewReaderCompletionsCanArriveInEitherOrder(){
            for(int mode=0;mode<2;mode++){
                var b=Batch();var command=new CommandBuffer{name="VG retained diagnostic"};IDisposable held=null;
                try{
                    b.CollectDrawDiagnostics=true;b.Arguments.SetData(new uint[]{384,0,0,0,0,96,0,0,0,0});var buffers=Buffers(b);held=b.RetainBuffers();b.RecordDrawDiagnostics(command,0,Time.frameCount);
                    bool Pending()=>(bool)typeof(PlanetIndexedBatch).GetField("drawDiagnosticInFlight",Private).GetValue(b);
                    if(mode==0){Graphics.ExecuteCommandBuffer(command);double end=EditorApplication.timeSinceStartup+15;while(Pending()&&EditorApplication.timeSinceStartup<end){yield return null;}Assert.That(Pending(),Is.False);b.Dispose();foreach(var buffer in buffers){Assert.That(buffer.IsValid(),Is.True);}held.Dispose();}
                    else{b.Dispose();held.Dispose();for(int i=0;i<buffers.Length;i++){Assert.That(buffers[i].IsValid(),Is.EqualTo(i==5),"only diagnostic arguments remain");}Graphics.ExecuteCommandBuffer(command);double end=EditorApplication.timeSinceStartup+15;while(Pending()&&EditorApplication.timeSinceStartup<end){yield return null;}Assert.That(Pending(),Is.False);}
                    foreach(var buffer in buffers){Assert.That(buffer.IsValid(),Is.False);}
                }finally{AsyncGPUReadback.WaitAllRequests();held?.Dispose();b.Dispose();command.Release();}
            }
        }
        private static PlanetHeightTerrainSource Source(GameObject go){
            RequireGpu();go.SetActive(false);var s=go.AddComponent<PlanetHeightTerrainSource>();typeof(VirtualGeometryClusterSource).GetField("poolCapacity",Private).SetValue(s,128);typeof(PlanetHeightTerrainSource).GetField("workerCount",Private).SetValue(s,0);
            s.GridQuads=8;s.Configure(PlanetZeroHeightProvider.Instance,128,14,4);s.GenerationBudget=128;s.BuildMillisecondsPerFrame=1000;s.IndexedTerrain=true;s.PackedTerrain=true;s.ExactTerrainSlots=32;go.SetActive(true);
            typeof(PlanetLayerSource).GetMethod("FlushRequests",Private).Invoke(s,null);typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",Private).SetValue(s,-1);typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",Private).Invoke(s,new object[]{default(ScriptableRenderContext),new List<Camera>()});return s;
        }
        private static void Build(RenderGraph graph,CommandBuffer cmd,Action<RenderGraph> body){
            cmd.Clear();graph.BeginRecording(new RenderGraphParameters{commandBuffer=cmd,currentFrameIndex=Time.frameCount,scriptableRenderContext=default});try{body(graph);graph.EndRecordingAndExecute();}catch(Exception e){graph.ResetGraphAndLogException(e);throw;}graph.EndFrame();
        }
        private sealed class Capture{internal bool Done;internal uint Value;}
        private sealed class Data{internal BufferHandle Input;internal Capture Capture;}
        private static void ReadInput(RenderGraph graph,GraphicsBuffer input,Capture capture){
            using(var builder=graph.AddUnsafePass<Data>("VG held view input",out var data)){
                data.Input=graph.ImportBuffer(input);data.Capture=capture;builder.UseBuffer(data.Input,AccessFlags.Read);builder.AllowPassCulling(false);
                builder.SetRenderFunc((Data d,UnsafeGraphContext context)=>{var result=d.Capture;context.cmd.RequestAsyncReadback((GraphicsBuffer)d.Input,q=>{if(!q.hasError){result.Value=q.GetData<uint>()[0];result.Done=true;}});});
            }
        }
        private static IEnumerator Await(Func<bool> done,string message){double end=EditorApplication.timeSinceStartup+15;while(!done()&&EditorApplication.timeSinceStartup<end){yield return null;}Assert.That(done(),Is.True,message);}
        private static void Drain(PlanetGpuTerrainPool pool){if(pool==null){return;}pool.Dispose();PlanetGpuTerrainDispatcher.DrainForShutdown();Assert.That(pool.IsDisposed,Is.True);}
        [UnityTest] public IEnumerator ContextFencesReleaseOnlyTheirViewsAndTheBudgetRecoversAfterCompletion(){
            var go=new GameObject("VG bounded view ownership");PlanetGpuTerrainPool pool=null;var graph=new RenderGraph("VG bounded view ownership");var first=new CommandBuffer{name="VG first view"};var second=new CommandBuffer{name="VG second view"};var third=new CommandBuffer{name="VG resumed view"};GraphicsBuffer state=null;PlanetGpuViewResources a=null,b=null;
            try{
                var source=Source(go);Assert.That(PlanetGpuTerrainPool.TryCreate(source,out pool,out _),Is.True);state=new GraphicsBuffer(GraphicsBuffer.Target.Structured,20,4);var words=new uint[20];words[12]=pool.Epoch;state.SetData(words);
                var inputA=new GraphicsBuffer(GraphicsBuffer.Target.Structured,4,4);inputA.SetData(new uint[]{111,0,0,0});var inputB=new GraphicsBuffer(GraphicsBuffer.Target.Structured,4,4);inputB.SetData(new uint[]{222,0,0,0});a=new PlanetGpuViewResources(Batch(),inputA);b=new PlanetGpuViewResources(Batch(),inputB);var argsA=a.Batch.Arguments;var argsB=b.Batch.Arguments;var captureA=new Capture();var captureB=new Capture();
                void Prepare(RenderGraph g,PlanetGpuViewResources resources,GraphicsBuffer input,Capture capture){Assert.That(pool.TryPrepare(g,PlanetGpuRecordBuffer.Import(g,state),out var view,out var error),Is.True,error);pool.HoldUntilContextCompletion(in view,resources.Retain());ReadInput(g,input,capture);PlanetGpuTerrainDispatcher.RecordAfterCameras(g);}
                Build(graph,first,g=>Prepare(g,a,inputA,captureA));Build(graph,second,g=>Prepare(g,b,inputB,captureB));a.Dispose();b.Dispose();Assert.That(pool.PendingContextFences,Is.EqualTo(2));int pending=pool.PendingOperations;string before=pool.PendingDescription;
                Assert.That(pool.TryPrepare(graph,default,out _,out string busy),Is.False);Assert.That(busy,Does.Contain("budget"));Assert.That(pool.PendingOperations,Is.EqualTo(pending));Assert.That(pool.PendingDescription,Is.EqualTo(before));Assert.That(pool.HeldViewCount,Is.EqualTo(2));
                Graphics.ExecuteCommandBuffer(first);yield return Await(()=>a.IsDisposed&&captureA.Done,"first view completion");Assert.That(captureA.Value,Is.EqualTo(111));Assert.That(inputA.IsValid(),Is.False);Assert.That(argsA.IsValid(),Is.False);Assert.That(b.IsDisposed,Is.False);Assert.That(inputB.IsValid()&&argsB.IsValid(),Is.True);
                Graphics.ExecuteCommandBuffer(second);yield return Await(()=>b.IsDisposed&&captureB.Done,"second view completion");Assert.That(captureB.Value,Is.EqualTo(222));Assert.That(inputB.IsValid()||argsB.IsValid(),Is.False);Assert.That(pool.HeldViewCount,Is.Zero);Assert.That(pool.PendingContextFences,Is.Zero);
                Build(graph,third,g=>{Assert.That(pool.TryPrepare(g,PlanetGpuRecordBuffer.Import(g,state),out _,out _),Is.True);PlanetGpuTerrainDispatcher.RecordAfterCameras(g);});Graphics.ExecuteCommandBuffer(third);yield return Await(()=>pool.PendingOperations==0,"resumed view completion");Assert.That(pool.Error,Is.Null);
            }finally{Drain(pool);a?.Dispose();b?.Dispose();graph.Cleanup();first.Release();second.Release();third.Release();state?.Dispose();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest] public IEnumerator AbandonedGraphAndDiagnosticRecoverOnlyAfterASuccessfulLaterFence(){
            var go=new GameObject("VG aborted view ownership");PlanetGpuTerrainPool pool=null;var graph=new RenderGraph("VG aborted view ownership");var abandoned=new CommandBuffer{name="VG abandoned graph"};var recovery=new CommandBuffer{name="VG recovery fence"};GraphicsBuffer state=null;PlanetGpuViewResources resources=null;
            try{
                var source=Source(go);Assert.That(PlanetGpuTerrainPool.TryCreate(source,out pool,out _),Is.True);state=new GraphicsBuffer(GraphicsBuffer.Target.Structured,20,4);var words=new uint[20];words[12]=pool.Epoch;state.SetData(words);var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,4,4);resources=new PlanetGpuViewResources(Batch(),input);var arguments=resources.Batch.Arguments;resources.Batch.CollectDrawDiagnostics=true;
                Build(graph,abandoned,g=>{Assert.That(pool.TryPrepare(g,PlanetGpuRecordBuffer.Import(g,state),out var view,out _),Is.True);pool.HoldUntilContextCompletion(in view,resources.Retain());PlanetGpuTerrainDispatcher.RecordAfterCameras(g);});resources.Batch.RecordDrawDiagnostics(abandoned,0,Time.frameCount);abandoned.Clear();resources.Dispose();pool.AbortRecording("controlled view recording abort");
                Assert.That(pool.IsDisposed,Is.False);Assert.That(input.IsValid()&&arguments.IsValid(),Is.True);Assert.That(pool.PendingOperations,Is.GreaterThan(0));
                Build(graph,recovery,g=>PlanetGpuTerrainDispatcher.RecordAfterCameras(g));Graphics.ExecuteCommandBuffer(recovery);yield return Await(()=>pool.IsDisposed,"aborted Graph recovery fence");Assert.That(resources.IsDisposed,Is.True);Assert.That(input.IsValid()||arguments.IsValid(),Is.False);Assert.That(pool.PendingOperations,Is.Zero);Assert.That(source.PoolVertices.IsValid(),Is.True);
            }finally{Drain(pool);resources?.Dispose();graph.Cleanup();abandoned.Release();recovery.Release();state?.Dispose();UnityEngine.Object.DestroyImmediate(go);}
        }
    }
}
