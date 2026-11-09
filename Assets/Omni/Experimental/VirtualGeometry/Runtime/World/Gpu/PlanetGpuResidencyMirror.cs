using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualGeometry.World{
    /// <summary>GPU選択が読むsnapshotの照合結果。現在の描画cutの公開許可ではない。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuResidentProbeResult{
        public const int Stride=32;
        public uint4 Identity,Status;
        public PlanetGpuResidency Residency=>(PlanetGpuResidency)Identity.x;
        public uint Slot=>Identity.y;
        public uint Generation=>Identity.z;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct PlanetGpuReadyPatch{public uint Slot,Generation;}

    /// <summary>consumerごとに実Layerのresident/ready差分を保持する。1つの読取りが終わるまでGPU表を書き換えない。</summary>
    public sealed class PlanetGpuResidencyMirror:IDisposable{
        private static readonly HashSet<PlanetGpuResidencyMirror> active=new HashSet<PlanetGpuResidencyMirror>();
        private readonly PlanetGpuResidencyBuilder builder;
        private readonly PlanetGpuKey[] keys;
        private readonly bool[] occupied;
        private readonly uint[] ready;
        private readonly HashSet<int> readyDirty=new HashSet<int>();
        private struct UpdateValue{public PlanetGpuKey Key;public uint Generation;public bool Ready,Assigned;}
        // GPUが読む版のackを先に確定し、その間の変更はslotごとの最新値から次の差分へ移す。
        private readonly Dictionary<int,UpdateValue> queued=new Dictionary<int,UpdateValue>();
        private readonly ComputeShader patchShader,probeShader;
        private GraphicsBuffer table,readyBuffer,status;
        private long readyRevision;
        private bool disposed;
        public bool Pending{get;private set;}
        public static int ActiveReadbacks=>active.Count;
        public uint Epoch{get;}
        public int PoolCapacity=>keys.Length;
        public int TableCapacity=>builder.Capacity;
        public int ResidentCount=>builder.Count;
        public int LastTablePatchEntries{get;private set;}
        public int LastReadyPatchEntries{get;private set;}
        public long GpuBytes=>(long)TableCapacity*48+PoolCapacity*4L+8;
        public string SubmissionError{get;private set;}
        static PlanetGpuResidencyMirror(){
            Application.quitting+=DrainForShutdown;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload+=DrainForShutdown;
#endif
        }
        private static void DrainForShutdown(){if(active.Count>0){AsyncGPUReadback.WaitAllRequests();}}
        public PlanetGpuResidencyMirror(int poolCapacity,uint epoch){
            if(poolCapacity<1||epoch==0||!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){throw new ArgumentException("GPU residency mirror unavailable");}
            int capacity=2;while(capacity<poolCapacity*2L){if(capacity>1<<25){throw new ArgumentOutOfRangeException(nameof(poolCapacity));}capacity*=2;}
            if(capacity*48L>128L*1024*1024){throw new ArgumentOutOfRangeException(nameof(poolCapacity));}
            Epoch=epoch;builder=new PlanetGpuResidencyBuilder(capacity,poolCapacity,epoch);keys=new PlanetGpuKey[poolCapacity];occupied=new bool[poolCapacity];ready=new uint[poolCapacity];
            patchShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryResidencyApply");
            probeShader=Resources.Load<ComputeShader>("VirtualGeometryCompute/VirtualGeometryResidencyProbe");
            if(patchShader==null||probeShader==null){throw new InvalidOperationException("GPU residency kernels unavailable");}
            try{
                table=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity,48);
                readyBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,poolCapacity,4);readyBuffer.SetData(ready);
                status=new GraphicsBuffer(GraphicsBuffer.Target.Structured,2,4);status.SetData(new uint[2]);
            }catch{ReleaseBuffers();throw;}
        }
        /// <summary>slotの変更だけを反映する。slotの再利用では先に古いkeyを削除し、ready世代も更新する。</summary>
        public void Update(int slot,PlanetGpuKey key,uint generation,bool isReady,bool assigned=true){
            if(disposed){throw new ObjectDisposedException(nameof(PlanetGpuResidencyMirror));}
            if((uint)slot>=(uint)PoolCapacity||(assigned&&(!key.IsCanonical||generation==0))){throw new ArgumentOutOfRangeException();}
            if(Pending){queued[slot]=new UpdateValue{Key=key,Generation=generation,Ready=isReady,Assigned=assigned};return;}
            if(occupied[slot]&&(!assigned||!keys[slot].Equals(key))){builder.Remove(keys[slot]);occupied[slot]=false;}
            if(assigned){
                var update=builder.Upsert(new PlanetGpuResidentEntry{Key=key,Slot=(uint)slot,Generation=generation,Epoch=Epoch,Occupied=1});
                if(update==PlanetGpuTableUpdate.Full||update==PlanetGpuTableUpdate.SlotInUse){throw new InvalidOperationException("GPU resident mirror lost slot ownership: "+update);}
                keys[slot]=key;occupied[slot]=true;
            }
            uint current=assigned&&isReady?generation:0;
            if(current!=ready[slot]){ready[slot]=current;readyDirty.Add(slot);readyRevision++;}
        }
        private void ReleaseBuffers(){table?.Dispose();table=null;readyBuffer?.Dispose();readyBuffer=null;status?.Dispose();status=null;}
        private sealed class Job:IDisposable{
            public GraphicsBuffer TablePatch,ReadyPatch;public IPlanetGpuResidencyOperation Operation;
            public void Dispose(){TablePatch?.Dispose();ReadyPatch?.Dispose();Operation?.Dispose();}
        }
        /// <summary>差分適用→lookup→小さなreadbackを同じqueueへ置く。callbackは取消後も1度呼び、callerのslot保護を返せるようにする。</summary>
        public bool TryProbe(PlanetGpuKey[] query,Action<PlanetGpuResidentProbeResult[],string> complete,out string reason){
            reason=null;if(disposed){reason="resident mirror retired";return false;}if(Pending){reason="resident mirror readback pending";return false;}
            var operation=new PlanetGpuResidencyProbeOperation(query,probeShader,complete);
            try{if(TryRun(operation,out reason)){return true;}operation.Dispose();return false;}catch{operation.Dispose();throw;}
        }
        /// <summary>実snapshot上で誤差評価と分割1回を行う。描画cutへの公開はcontrollerが別に検証する。</summary>
        public bool TryRefine(PlanetGpuSelectionRoundInput input,Action<PlanetGpuSelectionRound,string> complete,out string reason){
            reason=null;if(disposed){reason="resident mirror retired";return false;}if(Pending){reason="resident mirror readback pending";return false;}
            var operation=new PlanetGpuSelectionOperation(input,complete);
            try{if(TryRun(operation,out reason)){return true;}operation.Dispose();return false;}catch{operation.Dispose();throw;}
        }
        private bool TryRun(IPlanetGpuResidencyOperation operation,out string reason){
            reason=null;
            if(disposed){reason="resident mirror retired";return false;}if(Pending){reason="resident mirror readback pending";return false;}
            var patch=builder.BuildPatch();var packet=patch.CreateScatterEntries();long readyVersion=readyRevision;
            var indices=new int[readyDirty.Count];readyDirty.CopyTo(indices);Array.Sort(indices);
            var readyPacket=new PlanetGpuReadyPatch[indices.Length];for(int i=0;i<indices.Length;i++){readyPacket[i]=new PlanetGpuReadyPatch{Slot=(uint)indices[i],Generation=ready[indices[i]]};}
            var job=new Job{Operation=operation};var command=new CommandBuffer{name="VG resident snapshot delta and lookup"};bool finished=false,emergency=false;
            Action<AsyncGPUReadbackRequest,bool> receive=(request,isEmergency)=>{
                if(finished||(emergency&&!isEmergency)){return;}finished=true;Pending=false;active.Remove(this);
                string error=null;
                try{
                    if(operation.Read(request,out error)&&!disposed){builder.Acknowledge(patch);if(readyVersion==readyRevision){readyDirty.Clear();}}
                    if(disposed){error="resident mirror retired";}
                }catch(Exception exception){error="resident readback exception: "+exception.Message;}
                try{if(!disposed){foreach(var pair in queued){var value=pair.Value;Update(pair.Key,value.Key,value.Generation,value.Ready,value.Assigned);}}}
                catch(Exception exception){error="resident queued update failed: "+exception.Message;}
                finally{queued.Clear();}
                try{operation.Finish(error);}catch(Exception exception){Debug.LogException(exception);}
                finally{job.Dispose();if(disposed&&!Pending){ReleaseBuffers();}}
            };
            try{
                job.TablePatch=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,packet.Length),52);job.TablePatch.SetData(packet.Length==0?new PlanetGpuResidentPatchEntry[1]:packet);
                job.ReadyPatch=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,readyPacket.Length),8);job.ReadyPatch.SetData(readyPacket.Length==0?new PlanetGpuReadyPatch[1]:readyPacket);
                command.SetComputeIntParam(patchShader,"_PlanetPatchCount",packet.Length);command.SetComputeIntParam(patchShader,"_PlanetMutableCapacity",TableCapacity);
                command.SetComputeIntParam(patchShader,"_PlanetPatchEpoch",(int)Epoch);command.SetComputeIntParam(patchShader,"_PlanetPatchSlotCapacity",PoolCapacity);
                foreach(string name in new[]{"ResetPatch","ValidatePatch","ApplyPatch"}){
                    int kernel=patchShader.FindKernel(name);command.SetComputeBufferParam(patchShader,kernel,"_PlanetResidentPatch",job.TablePatch);command.SetComputeBufferParam(patchShader,kernel,"_PlanetPatchStatus",status);
                    if(name!="ValidatePatch"){command.SetComputeBufferParam(patchShader,kernel,"_PlanetMutableTable",table);}
                    command.DispatchCompute(patchShader,kernel,name=="ResetPatch"?1:Math.Max(1,(packet.Length+63)/64),1,1);
                }
                command.SetComputeIntParam(probeShader,"_ReadyPatchCount",readyPacket.Length);command.SetComputeIntParam(probeShader,"_PlanetReadyCapacity",PoolCapacity);
                foreach(string name in new[]{"ResetReady","ValidateReady","ApplyReady"}){
                    int kernel=probeShader.FindKernel(name);command.SetComputeBufferParam(probeShader,kernel,"_ReadyPatch",job.ReadyPatch);command.SetComputeBufferParam(probeShader,kernel,"_SnapshotStatus",status);
                    if(name!="ValidateReady"){command.SetComputeBufferParam(probeShader,kernel,"_MutableReady",readyBuffer);}
                    command.DispatchCompute(probeShader,kernel,name=="ResetReady"?1:Math.Max(1,(readyPacket.Length+63)/64),1,1);
                }
                var snapshot=new PlanetGpuResidencySnapshot(table,readyBuffer,status,TableCapacity,patch.MaximumProbeLength,PoolCapacity,Epoch);
                operation.Record(command,in snapshot);command.RequestAsyncReadback(operation.Completion,request=>receive(request,false));
            }catch{command.Release();job.Dispose();throw;}
            LastTablePatchEntries=packet.Length;LastReadyPatchEntries=readyPacket.Length;Pending=true;SubmissionError=null;active.Add(this);
            try{Graphics.ExecuteCommandBuffer(command);}
            catch(Exception exception){
                SubmissionError=exception.ToString();emergency=true;
                try{AsyncGPUReadback.Request(operation.Completion,request=>receive(request,true));}
                catch(Exception second){SubmissionError+="; completion readback unavailable: "+second;Debug.LogError(SubmissionError);}
            }finally{command.Release();}
            return true;
        }
        /// <summary>GPU読取り中のmirrorはcallbackまで資源を残す。</summary>
        public void Dispose(){if(disposed){return;}disposed=true;if(!Pending){ReleaseBuffers();}}
    }
}
