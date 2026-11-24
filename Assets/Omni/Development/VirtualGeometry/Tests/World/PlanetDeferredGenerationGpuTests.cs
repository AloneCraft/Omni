using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using VirtualizedGeometry;
using LogicalScalar=Omni.Logical.Scalar;

namespace VirtualGeometry.World.Tests{
    /// <summary>既存poolへ実dispatchし、readback後の公開と、旧poolの書込み完了までの保持を検証する。</summary>
    public sealed class PlanetDeferredGenerationGpuTests{
        public sealed class FenceSource:VirtualGeometryClusterSource{
            public ComputeShader Shader;
            public int Submitted,Completed,Published;
            public string CallbackError;
            protected override VirtualGeometryGridLayout CreateLayout()=>new VirtualGeometryGridLayout(8,8);
            protected override void OnDeferredSlotReady(int slot,in PlanetGpuGenerationResult result){Published++;}
            protected override void GenerateSlots(IReadOnlyList<int> slots){
                foreach(int slot in slots){
                    if(!TryBeginDeferredGeneration(slot,out var lease)){throw new InvalidOperationException("GPU lease unavailable");}
                    var owner=DeferredGenerationLeases;
                    LogicalScalar.TryFromFloat(128,out var radius);var key=PlanetCellKey.Root(4);
                    PlanetCellFrame.TryCreate(in key,in radius,out var frame);
                    var task=PlanetGpuGenerationTask.Create(in frame,128,8,slot,lease.Version,1,0,0,0,0,0,0,0,0,lease.PoolEpoch,lease.Serial);
                    var input=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,96);
                    var patch=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,80);
                    var octave=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,64);
                    var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,48);
                    input.SetData(new[]{task});patch.SetData(new PlanetGpuCubicPatch[1]);octave.SetData(new PlanetGpuGenerationOctave[1]);output.SetData(new PlanetGpuGenerationResult[1]);
                    int kernel=Shader.FindKernel("Generate");
                    Shader.SetBuffer(kernel,"_Tasks",input);Shader.SetBuffer(kernel,"_Patches",patch);Shader.SetBuffer(kernel,"_Octaves",octave);
                    Shader.SetBuffer(kernel,"_Vertices",PoolVertices);Shader.SetBuffer(kernel,"_ClusterBounds",ClusterBounds);Shader.SetBuffer(kernel,"_Results",output);
                    Shader.SetInt("_TaskCount",1);Shader.SetInt("_PatchCount",0);Shader.SetInt("_OctaveCount",0);Shader.SetInt("_PoolSlots",PoolCapacity);Shader.SetInt("_GridQuads",8);Shader.SetInt("_CompactOutput",0);Shader.SetInt("_OutputVertexSlots",PoolCapacity);
                    Shader.Dispatch(kernel,1,1,1);Submitted++;
                    AsyncGPUReadback.Request(output,request=>{
                        try{
                            var result=request.hasError?default:request.GetData<PlanetGpuGenerationResult>()[0];
                            CompleteDeferredGeneration(owner,in lease,in result,request.hasError);
                            if(request.hasError){CallbackError="GPU readback failed";}
                        }catch(Exception error){CallbackError=error.ToString();}
                        finally{input.Dispose();patch.Dispose();octave.Dispose();output.Dispose();Completed++;}
                    });
                }
            }
            public int AllocateAndRequest(){Assert.That(TryAllocateSlot(out int slot),Is.True);RequestGeneration(slot);return slot;}
            public void Release(int slot)=>ReleaseSlot(slot);
            public bool Allocate(out int slot)=>TryAllocateSlot(out slot);
            public bool Ready(int slot)=>IsReady(slot);
            public void Tick()=>typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(this,new object[]{default(ScriptableRenderContext),new List<Camera>()});
            public void Recreate(){OnDisable();OnEnable();}
        }
        private static FenceSource Create(out GameObject go){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("GPU asynchronous readback unavailable; lifecycle unverified.");}
            go=new GameObject("Real deferred VG generation");go.SetActive(false);var source=go.AddComponent<FenceSource>();
            typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,2);
            source.Shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/Gpu/PlanetGpuGeneration.compute");Assert.That(source.Shader,Is.Not.Null);
            go.SetActive(true);return source;
        }
        private static IEnumerator Await(FenceSource source){
            double deadline=EditorApplication.timeSinceStartup+15;
            while(source.Completed!=source.Submitted&&EditorApplication.timeSinceStartup<deadline){yield return null;}
            Assert.That(source.Completed,Is.EqualTo(source.Submitted),"GPU completion did not arrive within 15 seconds");
            Assert.That(source.CallbackError,Is.Null);
        }
        [UnityTest]
        public IEnumerator ActualDispatchPublishesThePoolOnlyAfterReadback(){
            var source=Create(out var go);
            try{
                int slot=source.AllocateAndRequest();source.Tick();Assert.That(source.Ready(slot),Is.False);Assert.That(source.PendingGeneration,Is.EqualTo(1));
                yield return Await(source);
                Assert.That(source.Ready(slot),Is.True);Assert.That(source.PendingGeneration,Is.Zero);Assert.That(source.Published,Is.EqualTo(1));
                var vertices=source.ReadbackSlotVerticesForDiagnostics(slot);Assert.That(vertices.Length,Is.EqualTo(117));
                foreach(var vertex in vertices){Assert.That(float.IsFinite(vertex.Position.x)&&float.IsFinite(vertex.Position.y)&&float.IsFinite(vertex.Position.z),Is.True);Assert.That(vertex.Normal.sqrMagnitude,Is.EqualTo(1).Within(.001));}
            }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest]
        public IEnumerator RetiredPoolStaysAliveUntilItsRealGpuWriterFinishes(){
            var source=Create(out var go);
            try{
                int old=source.AllocateAndRequest();source.Tick();source.Release(old);
                Assert.That(source.Allocate(out int other),Is.True);Assert.That(other,Is.Not.EqualTo(old));Assert.That(source.Allocate(out _),Is.False);
                source.Recreate();Assert.That(source.Allocate(out int current),Is.True);Assert.That(current,Is.EqualTo(old));
                yield return Await(source);
                Assert.That(source.Published,Is.Zero);Assert.That(source.Ready(current),Is.False);Assert.That(source.PendingGeneration,Is.Zero);
            }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        }
    }
}
