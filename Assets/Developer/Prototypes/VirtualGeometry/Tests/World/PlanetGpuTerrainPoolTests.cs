using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.TestTools;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetGpuTerrainPoolTests{
        private static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        private static PlanetHeightTerrainSource Create(GameObject go,out PlanetCellKey leaf){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Native GPU pool unavailable");}
            go.SetActive(false);var source=go.AddComponent<PlanetHeightTerrainSource>();typeof(VirtualGeometryClusterSource).GetField("poolCapacity",Private).SetValue(source,128);typeof(PlanetHeightTerrainSource).GetField("workerCount",Private).SetValue(source,0);
            source.GridQuads=8;source.Configure(PlanetZeroHeightProvider.Instance,128,14,4);source.GenerationBudget=128;source.BuildMillisecondsPerFrame=1000;source.IndexedTerrain=true;source.ExactTerrainSlots=32;source.PackedTerrain=true;go.SetActive(true);leaf=PlanetCellKey.Root(4).Child(0);source.Request(in leaf,1);
            typeof(PlanetLayerSource).GetMethod("FlushRequests",Private).Invoke(source,null);typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",Private).SetValue(source,-1);typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",Private).Invoke(source,new object[]{default(ScriptableRenderContext),new List<Camera>()});
            var touched=(int[])typeof(PlanetLayerSource).GetField("touchedFrame",Private).GetValue(source);for(int i=0;i<touched.Length;i++){touched[i]=-1;}return source;
        }
        private static PlanetGpuTerrainPool Pool(PlanetHeightTerrainSource source){Assert.That(PlanetGpuTerrainPool.TryCreate(source,out var pool,out string error),Is.True,error);return pool;}
        private static void Execute(RenderGraph graph,CommandBuffer cmd,Action<RenderGraph> record){
            cmd.Clear();graph.BeginRecording(new RenderGraphParameters{commandBuffer=cmd,currentFrameIndex=Time.frameCount,scriptableRenderContext=default});
            try{record(graph);graph.EndRecordingAndExecute();}catch(Exception e){graph.ResetGraphAndLogException(e);throw;}
            Graphics.ExecuteCommandBuffer(cmd);graph.EndFrame();
        }
        private static void Drain(PlanetGpuTerrainPool pool){
            if(pool==null){return;}AsyncGPUReadback.WaitAllRequests();pool.Dispose();if(pool.IsDisposed){return;}
            var graph=new RenderGraph("VG pool test drain");var cmd=new CommandBuffer{name="VG pool test drain"};
            try{Execute(graph,cmd,g=>PlanetGpuTerrainDispatcher.RecordAfterCameras(g));AsyncGPUReadback.WaitAllRequests();Assert.That(pool.IsDisposed,Is.True,"pool teardown must finish after the queue fence");}
            finally{graph.Cleanup();cmd.Release();}
        }
        private static IEnumerator Complete(PlanetGpuTerrainPool pool,string stage=""){double end=EditorApplication.timeSinceStartup+15;while(pool.PendingOperations!=0&&EditorApplication.timeSinceStartup<end){yield return null;}Assert.That(pool.PendingOperations,Is.Zero,"GPU pool callback deadline "+stage+" "+pool.PendingDescription);Assert.That(pool.Error,Is.Null);}
        private static void SubmitSrpFrame(){
            var go=new GameObject("VG queue submission camera");var target=new RenderTexture(32,32,24);
            try{var camera=go.AddComponent<Camera>();camera.enabled=false;camera.cullingMask=0;target.Create();RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});}
            finally{target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(go);}
        }
        [Test] public void OwnedConsumerAvoidsExistingIdentityAndUnusedPoolReleasesImmediately(){
            var go=new GameObject("VG pool consumer");PlanetGpuTerrainPool pool=null;
            try{
                var source=Create(go,out _);Assert.That(source.TryGetGpuGeometryPatch(int.MinValue,out var existing,out _),Is.True);pool=Pool(source);Assert.That(PlanetGpuTerrainPool.TryCreate(source,out _,out _),Is.False);pool.Dispose();Assert.That(pool.IsDisposed,Is.True);
                Assert.That(source.AcknowledgeGpuGeometryPatch(int.MinValue,existing),Is.True,"owner teardown cannot remove another consumer");Assert.That(source.TryBeginGpuRetirementTracking(out var tracker,out _),Is.True);tracker.CloseAfterGpuFence();
            }finally{Drain(pool);UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest] public IEnumerator SharedPoolQueuesGpuRetirementAndCancellationForAllViews(){for(int mode=0;mode<3;mode++){yield return Transaction(mode);}}
        private static IEnumerator Transaction(int mode){
            var go=new GameObject("VG pool transaction");PlanetGpuTerrainPool pool=null;var buffers=new List<GraphicsBuffer>();var graph=new RenderGraph("VG pool transaction");var cmd=new CommandBuffer{name="VG pool transaction"};
            GraphicsBuffer Buffer<T>(T[] data,int stride) where T:struct{var b=new GraphicsBuffer(GraphicsBuffer.Target.Structured,data.Length,stride);b.SetData(data);buffers.Add(b);return b;}
            try{
                var source=Create(go,out var leaf);pool=Pool(source);Assert.That(source.TryGetGpuGeometryPatch(9,out var metadata,out _),Is.True);PlanetGpuGeometryPatchEntry entry=default;foreach(var e in metadata.Entries){if(e.Geometry.Identity.z!=0){entry=e;}}Assert.That(entry.Ready,Is.Not.Zero);
                var stateWords=new uint[20];stateWords[12]=pool.Epoch;var state=Buffer(stateWords,4);
                var activeSlots=Buffer(new[]{entry.Slot},4);var activeState=Buffer(new uint[]{1,pool.Epoch,17,30,29,1},4);
                Execute(graph,cmd,g=>{
                    Assert.That(pool.TryPrepare(g,PlanetGpuRecordBuffer.Import(g,state),out var view,out var error),Is.True,error);
                    if(mode==1){
                        var usageShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryTerrainUsage");Assert.That(usageShader,Is.Not.Null);
                        var usage=PlanetGpuRecordUsageGraph.Record(g,usageShader,PlanetGpuRecordBuffer.Import(g,activeSlots),PlanetGpuRecordBuffer.Import(g,activeState),view.Geometry,pool.Epoch,17,29);
                        pool.MarkUsage(g,in view,usage.References,usage.State);
                    }
                    pool.RequestRetirement();Assert.That(PlanetGpuTerrainDispatcher.RecordAfterCameras(g),Is.True);if(mode==2){source.Touch(in leaf);}
                });
                yield return Complete(pool,"mode="+mode);
                Assert.That(pool.LastReleasedCount,Is.EqualTo(mode==0?1:0));Assert.That(source.IsReady(in leaf),Is.EqualTo(mode!=0));Assert.That(pool.LastCompletedBatchSerial,Is.Not.Zero);
                if(mode==2){Execute(graph,cmd,g=>PlanetGpuTerrainDispatcher.RecordAfterCameras(g));SubmitSrpFrame();yield return Complete(pool,"cancellation after SRP submission");Assert.That(pool.Tracker.Pending,Is.Null);var ready=new uint[128];pool.Ready.GetData(ready);Assert.That(ready[entry.Slot],Is.EqualTo(entry.Ready));}
            }finally{Drain(pool);graph.Cleanup();cmd.Release();foreach(var b in buffers){b.Dispose();}UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest] public IEnumerator RebuildAndDisposeKeepOldPoolUntilItsQueuedCompletion(){
            var go=new GameObject("VG pool rebuild");PlanetGpuTerrainPool pool=null;var graph=new RenderGraph("VG pool rebuild");var cmd=new CommandBuffer{name="VG pool rebuild"};GraphicsBuffer state=null;
            try{
                var source=Create(go,out _);pool=Pool(source);var oldVertices=pool.Vertices;var oldIdentity=pool.Identity;var words=new uint[20];words[12]=pool.Epoch;state=new GraphicsBuffer(GraphicsBuffer.Target.Structured,20,4);state.SetData(words);
                GraphicsBuffer newVertices=null;Execute(graph,cmd,g=>{Assert.That(pool.TryPrepare(g,PlanetGpuRecordBuffer.Import(g,state),out _,out _),Is.True);pool.RequestRetirement();PlanetGpuTerrainDispatcher.RecordAfterCameras(g);typeof(PlanetLayerSource).GetMethod("Rebuild",Private).Invoke(source,null);newVertices=source.PoolVertices;pool.Dispose();});if(pool.PendingOperations!=0){Assert.That(oldVertices.IsValid(),Is.True);Assert.That(oldIdentity.IsValid(),Is.True);Assert.That(pool.IsDisposed,Is.False);}
                double end=EditorApplication.timeSinceStartup+15;while(!pool.IsDisposed&&EditorApplication.timeSinceStartup<end){yield return null;}Assert.That(pool.IsDisposed,Is.True);Assert.That(oldVertices.IsValid(),Is.False);Assert.That(oldIdentity.IsValid(),Is.False);Assert.That(newVertices.IsValid(),Is.True);Assert.That(source.Evictions,Is.Zero);
            }finally{Drain(pool);graph.Cleanup();cmd.Release();state?.Dispose();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest] public IEnumerator ReusedGraphPassDataAndLaterWorkRemainOwnedUntilTheirOwnFences(){
            var go=new GameObject("VG pool repeated Graph");PlanetGpuTerrainPool pool=null;var graph=new RenderGraph("VG pool repeated Graph");var cmd=new CommandBuffer{name="VG pool repeated Graph"};GraphicsBuffer state=null;
            try{
                var source=Create(go,out _);pool=Pool(source);var words=new uint[20];words[12]=pool.Epoch;state=new GraphicsBuffer(GraphicsBuffer.Target.Structured,20,4);state.SetData(words);
                for(int i=0;i<PlanetGpuTerrainPool.MaximumPendingContexts;i++){Execute(graph,cmd,g=>{Assert.That(pool.TryPrepare(g,PlanetGpuRecordBuffer.Import(g,state),out _,out _),Is.True);PlanetGpuTerrainDispatcher.RecordAfterCameras(g);});}
                pool.Dispose();if(pool.PendingOperations!=0){Assert.That(pool.IsDisposed,Is.False);}double end=EditorApplication.timeSinceStartup+15;while(!pool.IsDisposed&&EditorApplication.timeSinceStartup<end){yield return null;}
                Assert.That(pool.IsDisposed,Is.True);Assert.That(pool.Error,Is.Null);Assert.That(pool.PendingOperations,Is.Zero);
            }finally{Drain(pool);graph.Cleanup();cmd.Release();state?.Dispose();UnityEngine.Object.DestroyImmediate(go);}
        }
        [Test] public void ShutdownDrainsSubmittedWorkWithoutAContextTailAndLeavesTheLiveSourceReady(){
            var go=new GameObject("VG pool shutdown");PlanetGpuTerrainPool pool=null;var graph=new RenderGraph("VG pool shutdown source");var cmd=new CommandBuffer{name="VG pool shutdown source"};GraphicsBuffer state=null;
            try{
                var source=Create(go,out var leaf);pool=Pool(source);var words=new uint[20];words[12]=pool.Epoch;state=new GraphicsBuffer(GraphicsBuffer.Target.Structured,20,4);state.SetData(words);
                Execute(graph,cmd,g=>Assert.That(pool.TryPrepare(g,PlanetGpuRecordBuffer.Import(g,state),out _,out _),Is.True));
                PlanetGpuTerrainDispatcher.DrainForShutdown();Assert.That(pool.IsDisposed,Is.True);Assert.That(pool.PendingOperations,Is.Zero);Assert.That(PlanetGpuTerrainDispatcher.OwnerCount,Is.Zero);Assert.That(source.IsReady(in leaf),Is.True);Assert.That(source.PoolVertices.IsValid(),Is.True);
                Assert.That(source.TryBeginGpuRetirementTracking(out var tracker,out _),Is.True);tracker.CloseAfterGpuFence();
            }finally{Drain(pool);graph.Cleanup();cmd.Release();state?.Dispose();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest] public IEnumerator ActualSrpContextDispatchesAfterCameraAndCompletesTheSourceRetirement(){
            var go=new GameObject("VG pool SRP source");var cameraGo=new GameObject("VG pool SRP camera");PlanetGpuTerrainPool pool=null;var graph=new RenderGraph("VG pool SRP preparation");var cmd=new CommandBuffer{name="VG pool SRP preparation"};GraphicsBuffer state=null;RenderTexture target=null;
            bool cameraEnded=false,contextAfterCamera=false;Camera camera=null;
            Action<ScriptableRenderContext,Camera> onCamera=(context,current)=>{if(current==camera){cameraEnded=true;}};
            Action<ScriptableRenderContext,List<Camera>> onContext=(context,cameras)=>{if(cameras.Contains(camera)){contextAfterCamera=cameraEnded;}};
            try{
                var source=Create(go,out var leaf);pool=Pool(source);camera=cameraGo.AddComponent<Camera>();camera.enabled=false;camera.cullingMask=0;target=new RenderTexture(32,32,24);target.Create();
                var words=new uint[20];words[12]=pool.Epoch;state=new GraphicsBuffer(GraphicsBuffer.Target.Structured,20,4);state.SetData(words);
                Execute(graph,cmd,g=>Assert.That(pool.TryPrepare(g,PlanetGpuRecordBuffer.Import(g,state),out _,out _),Is.True));pool.RequestRetirement();
                int submissions=PlanetGpuTerrainDispatcher.ContextSubmissions;RenderPipelineManager.endCameraRendering+=onCamera;RenderPipelineManager.endContextRendering+=onContext;
                // 現行URPのStandardRequestは実ContextRenderingScopeを通る。
                RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                Assert.That(cameraEnded&&contextAfterCamera,Is.True);Assert.That(PlanetGpuTerrainDispatcher.ContextSubmissions,Is.GreaterThan(submissions));yield return Complete(pool);
                Assert.That(pool.LastReleasedCount,Is.EqualTo(1));Assert.That(source.IsReady(in leaf),Is.False);Assert.That(pool.LastCompletedBatchSerial,Is.Not.Zero);
            }finally{
                RenderPipelineManager.endCameraRendering-=onCamera;RenderPipelineManager.endContextRendering-=onContext;Drain(pool);graph.Cleanup();cmd.Release();state?.Dispose();target?.Release();if(target!=null){UnityEngine.Object.DestroyImmediate(target);}UnityEngine.Object.DestroyImmediate(cameraGo);UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
