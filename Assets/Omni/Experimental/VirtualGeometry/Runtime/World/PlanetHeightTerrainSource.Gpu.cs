using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace VirtualGeometry.World{
    public sealed partial class PlanetHeightTerrainSource{
        [SerializeField] private ComputeShader gpuGenerationShader;
        [SerializeField,Min(1)] private int maximumGpuInFlightCells=256;
        private PlanetGpuHeightInput[] gpuInputs;
        private int[] gpuInputVersions,gpuRejectedVersions;
        private readonly List<int> gpuCpuWork=new List<int>(),gpuDispatchSlots=new List<int>();
        private readonly HashSet<int> gpuReadyThisFrame=new HashSet<int>();
        /// <summary>明示指定でGPU生成を使う。N=8/16と対応した高さ供給元のみ。変更時は旧poolを完了まで保持して作り直す。</summary>
        public ComputeShader GpuGenerationShader{get=>gpuGenerationShader;set{if(gpuGenerationShader==value){return;}gpuGenerationShader=value;this.Rebuild();}}
        public int GpuSubmittedCells{get;private set;}
        public int GpuBuiltCells{get;private set;}
        public int GpuFailedCells{get;private set;}
        public int GpuFallbackInputs{get;private set;}
        public int GpuPendingInputs{get;private set;}
        public string GpuGenerationReason{get;private set;}
        public string LastGpuGenerationFailure{get;private set;}
        private bool GpuAvailable=>gpuGenerationShader!=null&&(GridQuads==8||GridQuads==16)&&(cellHeights==null||cellHeights is IPlanetGridHeightSource)&&SystemInfo.supportsComputeShaders&&SystemInfo.supportsAsyncGPUReadback;
        private bool HasCpuGenerationInput(int slot)=>builtVersion!=null&&slot>=0&&slot<builtVersion.Length&&slotVertices[slot]!=null&&builtVersion[slot]==SlotVersion(slot);
        private bool GpuProtected(int slot)=>RequiresCpuGeneration(slot)||CpuPromotionRequired(slot);
        private void InitializeGpuGenerationState(int capacity){
            gpuInputs=new PlanetGpuHeightInput[capacity];gpuInputVersions=new int[capacity];gpuRejectedVersions=new int[capacity];
            for(int slot=0;slot<capacity;slot++){gpuInputVersions[slot]=-1;gpuRejectedVersions[slot]=-1;}
            GpuSubmittedCells=0;GpuBuiltCells=0;GpuFailedCells=0;GpuFallbackInputs=0;GpuPendingInputs=0;GpuGenerationReason=null;LastGpuGenerationFailure=null;
        }
        private void ClearGpuGenerationState(){gpuInputs=null;gpuInputVersions=null;gpuRejectedVersions=null;gpuCpuWork.Clear();gpuDispatchSlots.Clear();gpuReadyThisFrame.Clear();}
        private bool HasGpuSnapshot(int slot)=>GpuAvailable&&gpuInputs!=null&&slot>=0&&slot<gpuInputs.Length&&gpuInputs[slot]!=null&&gpuInputVersions[slot]==SlotVersion(slot)&&!GpuProtected(slot);
        private bool IsGpuGenerationInputReady(int slot)=>gpuReadyThisFrame.Contains(slot)&&HasGpuSnapshot(slot);
        private IReadOnlyList<int> PrepareGpuGenerationInputs(IReadOnlyList<int> pendingSlots,long start){
            GpuPendingInputs=0;gpuReadyThisFrame.Clear();
            if(!GpuAvailable){
                GpuGenerationReason=gpuGenerationShader==null?"disabled":cellHeights!=null&&!(cellHeights is IPlanetGridHeightSource)?"CellHeights requires a variable-grid contract":GridQuads==64?"GPU kernel requires N=8 or N=16":"compute or asynchronous readback unavailable";
                return pendingSlots;
            }
            int limit=this.PackedVertexStorageActive?Math.Min(maximumGpuInFlightCells,PlanetGpuGenerationDispatch.MaximumPackedBatchCells):maximumGpuInFlightCells;
            GpuGenerationReason=null;gpuCpuWork.Clear();int prepared=0,available=Math.Max(0,limit-DeferredGenerationLeases.InFlightCount);
            long budget=(long)(buildMillisecondsPerFrame*.001*Stopwatch.Frequency);
            foreach(int slot in pendingSlots){
                int version=SlotVersion(slot);
                if(GpuProtected(slot)||HasCpuGenerationInput(slot)||gpuRejectedVersions[slot]==version||inFlight.Contains(((long)slot<<32)|(uint)version)){
                    gpuInputs[slot]=null;gpuCpuWork.Add(slot);continue;
                }
                if(available==0){GpuPendingInputs++;continue;}
                if(HasGpuSnapshot(slot)){gpuReadyThisFrame.Add(slot);available--;continue;}
                if(prepared>0&&Stopwatch.GetTimestamp()-start>=budget){GpuPendingInputs++;continue;}
                if(!TryGetSlotFrame(slot,out var frame)){gpuCpuWork.Add(slot);continue;}
                var status=PlanetGpuHeightInput.Prepare(heights,in frame,radius,GridQuads,Selector.QuadArc(frame.Key.Level),128,128,out var input,out string reason);
                prepared++;
                if(status==PlanetGpuHeightInputStatus.Ready){gpuInputs[slot]=input;gpuInputVersions[slot]=version;gpuReadyThisFrame.Add(slot);available--;}
                else if(status==PlanetGpuHeightInputStatus.Pending){GpuPendingInputs++;GpuGenerationReason=reason;}
                else{
                    gpuRejectedVersions[slot]=version;gpuInputs[slot]=null;gpuCpuWork.Add(slot);GpuFallbackInputs++;GpuGenerationReason=reason;
                    if(status==PlanetGpuHeightInputStatus.Invalid){LastGpuGenerationFailure=reason;}
                }
            }
            return gpuCpuWork;
        }
        private void DispatchGpuGenerationSlots(){
            if(gpuDispatchSlots.Count==0){return;}
            // batchごとの入力を所有させる。callbackはsource無効化後も旧poolのleaseを必ず完了する。
            var owner=DeferredGenerationLeases;
            var leases=new List<PlanetGpuGenerationLease>();var tasks=new List<PlanetGpuGenerationTask>();
            var patches=new List<PlanetGpuCubicPatch>();var octaves=new List<PlanetGpuGenerationOctave>();
            try{
                foreach(int slot in gpuDispatchSlots){
                    if(!IsGpuGenerationInputReady(slot)||!TryGetSlotFrame(slot,out var frame)){continue;}
                    if(!TryBeginDeferredGeneration(slot,out var lease)){continue;}
                    leases.Add(lease);var input=gpuInputs[slot];
                    int geometryStart=patches.Count;foreach(var patch in input.Basis.GeometryPatches){patches.Add(patch);}int geometryCount=patches.Count-geometryStart;
                    int shadingStart=patches.Count;foreach(var patch in input.Basis.ShadingPatches){patches.Add(patch);}int shadingCount=patches.Count-shadingStart;
                    int octaveStart=octaves.Count;foreach(var octave in input.Octaves){octaves.Add(octave);}
                    tasks.Add(PlanetGpuGenerationTask.Create(in frame,radius,GridQuads,slot,lease.Version,Selector.SkirtDepth(frame.Key.Level),
                        (float)(input.GeometryCenter-frame.HeightShift),(float)(input.ShadingCenter-frame.HeightShift),geometryStart,geometryCount,shadingStart,shadingCount,octaveStart,octaves.Count-octaveStart,lease.PoolEpoch,lease.Serial));
                    gpuInputs[slot]=null;
                }
                if(tasks.Count==0){return;}
                var tickets=leases.ToArray();
                var job=PlanetGpuGenerationDispatch.Submit(gpuGenerationShader,PoolVertices,ClusterBounds,GridQuads,PoolCapacity,tasks.ToArray(),patches.ToArray(),octaves.ToArray(),(index,result,failed)=>{
                    var lease=tickets[index];bool current=ReferenceEquals(owner,DeferredGenerationLeases);
                    var outcome=CompleteDeferredGeneration(owner,in lease,in result,failed);
                    if(!current){return;}
                    if(outcome==PlanetGpuGenerationCompletion.PublishReady){GpuBuiltCells++;}
                    else if(outcome==PlanetGpuGenerationCompletion.Retry){
                        gpuRejectedVersions[lease.Slot]=SlotVersion(lease.Slot);GpuFailedCells++;
                        LastGpuGenerationFailure=failed?"GPU completion readback or packed result rejected: status="+result.Identity.z+", slot="+lease.Slot:"GPU result rejected: status="+result.Identity.z+", slot="+lease.Slot;
                        UnityEngine.Debug.LogWarning(LastGpuGenerationFailure,this);
                    }
                },PackedVertexStorage);
                GpuSubmittedCells+=tasks.Count;
                if(job.SubmissionError!=null){LastGpuGenerationFailure=job.SubmissionError;UnityEngine.Debug.LogError(LastGpuGenerationFailure,this);}
            }catch(Exception error){
                // Submitのthrowはqueue投入前だけ。書込みがないleaseを返し、同じ割当ではCPUへ戻す。
                LastGpuGenerationFailure=error.ToString();UnityEngine.Debug.LogException(error,this);
                foreach(var lease in leases){
                    if(!ReferenceEquals(owner,DeferredGenerationLeases)){break;}
                    gpuRejectedVersions[lease.Slot]=SlotVersion(lease.Slot);GpuFailedCells++;
                    var unused=default(PlanetGpuGenerationResult);CompleteDeferredGeneration(owner,in lease,in unused,true);
                }
            }
        }
    }
}
