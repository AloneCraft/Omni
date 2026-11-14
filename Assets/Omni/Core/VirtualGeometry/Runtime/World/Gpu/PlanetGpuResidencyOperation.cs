using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualGeometry.World{
    /// <summary>同じcommand内だけで借りる、不変なresident/ready表。所有者はreadback完了まで保持する。</summary>
    internal readonly struct PlanetGpuResidencySnapshot{
        public readonly GraphicsBuffer Table,Ready,Status;
        public readonly int TableCapacity,MaximumProbe,PoolCapacity;
        public readonly uint Epoch;
        public PlanetGpuResidencySnapshot(GraphicsBuffer table,GraphicsBuffer ready,GraphicsBuffer status,int tableCapacity,int maximumProbe,int poolCapacity,uint epoch){
            Table=table;Ready=ready;Status=status;TableCapacity=tableCapacity;MaximumProbe=maximumProbe;PoolCapacity=poolCapacity;Epoch=epoch;
        }
        public void Bind(CommandBuffer command,ComputeShader shader,int kernel){
            command.SetComputeBufferParam(shader,kernel,"_PlanetResidentTable",Table);command.SetComputeBufferParam(shader,kernel,"_PlanetReadyGenerations",Ready);
            command.SetComputeIntParam(shader,"_PlanetTableCapacity",TableCapacity);command.SetComputeIntParam(shader,"_PlanetMaximumProbe",MaximumProbe);
            command.SetComputeIntParam(shader,"_PlanetReadyCapacity",PoolCapacity);command.SetComputeIntParam(shader,"_PlanetPoolEpoch",(int)Epoch);
        }
    }
    /// <summary>snapshotの読取りと完了資源をまとめる。Read成功は表の適用成功であり、cut公開の可否とは分ける。</summary>
    internal interface IPlanetGpuResidencyOperation:IDisposable{
        GraphicsBuffer Completion{get;}
        void Record(CommandBuffer command,in PlanetGpuResidencySnapshot snapshot);
        bool Read(AsyncGPUReadbackRequest request,out string error);
        void Finish(string error);
    }
    /// <summary>既存lookup診断も選択roundと同じsnapshot transactionで実行する。</summary>
    internal sealed class PlanetGpuResidencyProbeOperation:IPlanetGpuResidencyOperation{
        private GraphicsBuffer queries,results;
        private readonly int count;
        private readonly ComputeShader shader;
        private readonly Action<PlanetGpuResidentProbeResult[],string> complete;
        private PlanetGpuResidentProbeResult[] output;
        private uint epoch;
        public GraphicsBuffer Completion=>results;
        public PlanetGpuResidencyProbeOperation(PlanetGpuKey[] input,ComputeShader shader,Action<PlanetGpuResidentProbeResult[],string> complete){
            if(input==null||input.Length<1||input.Length>4096||shader==null||complete==null){throw new ArgumentException("Invalid residency query");}
            foreach(var key in input){if(!key.IsCanonical){throw new ArgumentException("Noncanonical query");}}
            count=input.Length;this.shader=shader;this.complete=complete;
            try{queries=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,32);queries.SetData(input);results=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,32);results.SetData(new PlanetGpuResidentProbeResult[count]);}
            catch{Dispose();throw;}
        }
        public void Record(CommandBuffer command,in PlanetGpuResidencySnapshot snapshot){
            epoch=snapshot.Epoch;int kernel=shader.FindKernel("Lookup");snapshot.Bind(command,shader,kernel);
            command.SetComputeIntParam(shader,"_QueryCount",count);command.SetComputeBufferParam(shader,kernel,"_Queries",queries);command.SetComputeBufferParam(shader,kernel,"_LookupResults",results);
            command.SetComputeBufferParam(shader,kernel,"_SnapshotStatus",snapshot.Status);command.DispatchCompute(shader,kernel,(count+63)/64,1,1);
        }
        public bool Read(AsyncGPUReadbackRequest request,out string error){
            error=null;if(request.hasError){error="resident snapshot readback failed";return false;}
            var data=request.GetData<PlanetGpuResidentProbeResult>();if(data.Length!=count){error="resident lookup count mismatch";return false;}
            output=data.ToArray();foreach(var item in output){if(item.Status.x!=0||item.Status.y!=0||item.Status.z!=epoch){error="resident delta validation failed";return false;}}
            return true;
        }
        public void Finish(string error)=>complete(output,error);
        public void Dispose(){queries?.Dispose();queries=null;results?.Dispose();results=null;}
    }
}
