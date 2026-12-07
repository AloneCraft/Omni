using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualGeometry.World.Tests{
    /// <summary>実際のcullと同じcommand queueから引数を読み、後続resetや破棄に取り違えない。</summary>
    public sealed class PlanetIndexedDrawDiagnosticsGpuTests{
        private static ComputeShader Shader(){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Compute/readback unavailable; indexed draw counters unverified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Resources/VirtualGeometryCompute/VirtualGeometryTerrainCull.compute");
            Assert.That(shader,Is.Not.Null);return shader;
        }
        private static void RecordCull(CommandBuffer command,ComputeShader shader,PlanetIndexedBatch batch,GraphicsBuffer bounds){
            int reset=shader.FindKernel("Reset"),cull=shader.FindKernel("Cull");
            command.SetComputeBufferParam(shader,reset,"_DrawArguments",batch.Arguments);command.DispatchCompute(shader,reset,1,1,1);
            command.SetComputeBufferParam(shader,cull,"_SelectedSlots",batch.SelectedSlots);command.SetComputeBufferParam(shader,cull,"_CellRecords",batch.CellRecords);
            command.SetComputeBufferParam(shader,cull,"_ClusterBounds",bounds);command.SetComputeBufferParam(shader,cull,"_VisibleClusters",batch.VisibleClusters);command.SetComputeBufferParam(shader,cull,"_DrawArguments",batch.Arguments);
            command.SetComputeIntParam(shader,"_SelectedCount",2);command.SetComputeIntParam(shader,"_GridClusterCount",batch.Topology.GridClusterCount);
            command.SetComputeIntParam(shader,"_ClustersPerCell",batch.Topology.ClusterCount);command.SetComputeIntParam(shader,"_FrustumEnabled",0);
            command.SetComputeIntParam(shader,"_CullDispatchWidth",64);command.SetComputeFloatParam(shader,"_MaximumScale",1);command.SetComputeMatrixParam(shader,"_AnchorToCull",Matrix4x4.identity);
            command.DispatchCompute(shader,cull,1,(2*batch.Topology.ClusterCount+63)/64,1);
        }
        [TestCase(8)] [TestCase(16)] [TestCase(64)]
        public void ReadbackKeepsItsSubmittedCutDespiteFollowingResetAndUpload(int n){
            var shader=Shader();using(var batch=new PlanetIndexedBatch(n,2,2,128L*1024*1024))
            using(var bounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,2*batch.Topology.ClusterCount,16))
            using(var command=new CommandBuffer()){
                bounds.SetData(new Vector4[2*batch.Topology.ClusterCount]);batch.Upload(new[]{1,0},2,new PlanetClusterRecord[2]);batch.CollectDrawDiagnostics=true;
                RecordCull(command,shader,batch,bounds);batch.RecordDrawDiagnostics(command,2,120);
                int reset=shader.FindKernel("Reset");command.SetComputeBufferParam(shader,reset,"_DrawArguments",batch.Arguments);command.DispatchCompute(shader,reset,1,1,1);
                Graphics.ExecuteCommandBuffer(command);batch.Upload(Array.Empty<int>(),0,new PlanetClusterRecord[2]);AsyncGPUReadback.WaitAllRequests();
                var sample=batch.LastDrawDiagnostics;Assert.That(sample.IsValid,Is.True,batch.DrawDiagnosticsError);
                Assert.That(sample.Frame,Is.EqualTo(120));Assert.That(sample.SelectedCells,Is.EqualTo(2));
                Assert.That(sample.GridTriangles,Is.EqualTo(4L*n*n));Assert.That(sample.SkirtTriangles,Is.EqualTo(32L*n));
                var now=new uint[10];batch.Arguments.GetData(now);Assert.That(now[1],Is.Zero);Assert.That(now[6],Is.Zero);
                // 同じframeの2回目と120frame未満の更新で、確定sampleを上書きしない。
                command.Clear();batch.RecordDrawDiagnostics(command,0,120);batch.RecordDrawDiagnostics(command,0,121);Graphics.ExecuteCommandBuffer(command);AsyncGPUReadback.WaitAllRequests();
                Assert.That(batch.LastDrawDiagnostics.Frame,Is.EqualTo(120));
                command.Clear();batch.RecordDrawDiagnostics(command,0,240);Graphics.ExecuteCommandBuffer(command);AsyncGPUReadback.WaitAllRequests();
                Assert.That(batch.LastDrawDiagnostics.Frame,Is.EqualTo(240));Assert.That(batch.LastDrawDiagnostics.SubmittedTriangles,Is.Zero);
            }
        }
        [Test]
        public void DisposalRetainsOnlyThePendingArgumentBufferAndRejectsLatePublication(){
            var shader=Shader();var batch=new PlanetIndexedBatch(8,2,2,128L*1024*1024);
            try{
                using(var bounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,10,16))
                using(var command=new CommandBuffer()){
                    bounds.SetData(new Vector4[10]);batch.Upload(new[]{0,1},2,new PlanetClusterRecord[2]);batch.CollectDrawDiagnostics=true;
                    RecordCull(command,shader,batch,bounds);batch.RecordDrawDiagnostics(command,2,12);Graphics.ExecuteCommandBuffer(command);
                    Assert.That(batch.LastDrawDiagnostics.IsValid,Is.False);
                    batch.Dispose();Assert.That(batch.Arguments,Is.Not.Null);Assert.That(batch.CellRecords,Is.Null);
                    AsyncGPUReadback.WaitAllRequests();Assert.That(batch.Arguments,Is.Null);Assert.That(batch.LastDrawDiagnostics.IsValid,Is.False);
                }
            }finally{AsyncGPUReadback.WaitAllRequests();batch.Dispose();}
        }
        [TestCase(true)] [TestCase(false)]
        public void GpuDiagnosticsReadTheSubmittedCountAndValidateItsView(bool valid){
            Shader();using(var batch=new PlanetIndexedBatch(8,8,8,128L*1024*1024))
            using(var state=new GraphicsBuffer(GraphicsBuffer.Target.Structured,6,4))
            using(var command=new CommandBuffer()){
                batch.CollectDrawDiagnostics=true;batch.Arguments.SetData(new uint[]{384,2,0,0,0,96,8,0,0,0});
                state.SetData(new uint[]{2,7,valid?11u:12u,1,13,1});
                batch.RecordGpuDrawDiagnostics(command,state,150,7,11,13);
                command.SetBufferData(state,new uint[]{7,7,99,1,13,1});
                command.SetBufferData(batch.Arguments,new uint[]{384,0,0,0,0,96,0,0,0,0});
                Graphics.ExecuteCommandBuffer(command);AsyncGPUReadback.WaitAllRequests();
                Assert.That(batch.LastDrawDiagnostics.IsValid,Is.EqualTo(valid));
                if(valid){Assert.That(batch.LastDrawDiagnostics.SelectedCells,Is.EqualTo(2));Assert.That(batch.LastDrawDiagnostics.SubmittedTriangles,Is.EqualTo(512));}
                else{Assert.That(batch.DrawDiagnosticsError,Does.Contain("submitted view"));}
            }
        }
    }
}
