using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualGeometry.World{
    /// <summary>1 batchの入力を所有し、同じgraphics queueの生成→readback後にだけslot所有者へ結果を渡す。</summary>
    public sealed class PlanetGpuGenerationDispatch{
        private static readonly HashSet<PlanetGpuGenerationDispatch> active=new HashSet<PlanetGpuGenerationDispatch>();
        public const int MaximumPackedBatchCells=256;
        private readonly GraphicsBuffer tasks,patches,octaves,results,scratch,packedCompletions;
        private readonly PlanetTerrainVertexPool packedPool;
        private readonly PlanetGpuGenerationTask[] expected;
        public long ScratchVertexBytes=>scratch==null?0:(long)scratch.count*32;
        private readonly Action<int,PlanetGpuGenerationResult,bool> complete;
        private readonly int count;
        private bool finished,emergencyReadback;
        public string SubmissionError{get;private set;}
        public static int ActiveBatches=>active.Count;
        static PlanetGpuGenerationDispatch(){
            Application.quitting+=DrainForShutdown;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload+=DrainForShutdown;
#endif
        }
        private static void DrainForShutdown(){
            // 通常のframeやOnDisableでは待たない。domainの破棄時だけ、callbackとbufferを取り残さない。
            if(active.Count!=0){AsyncGPUReadback.WaitAllRequests();}
        }
        private PlanetGpuGenerationDispatch(PlanetGpuGenerationTask[] input,PlanetGpuCubicPatch[] basis,PlanetGpuGenerationOctave[] noise,
            Action<int,PlanetGpuGenerationResult,bool> complete,PlanetTerrainVertexPool packedPool,int n){
            this.complete=complete;count=input.Length;this.packedPool=packedPool;expected=(PlanetGpuGenerationTask[])input.Clone();
            try{
                tasks=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,PlanetGpuGenerationTask.Stride);
                patches=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,basis.Length),PlanetGpuCubicPatch.Stride);
                octaves=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Math.Max(1,noise.Length),PlanetGpuGenerationOctave.Stride);
                results=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,PlanetGpuGenerationResult.Stride);
                if(packedPool!=null){
                    scratch=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(count*(n+1)*(n+5)),32);
                    packedCompletions=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,PlanetGpuPackedCompletion.Stride);
                    packedCompletions.SetData(new PlanetGpuPackedCompletion[count]);
                }
                tasks.SetData(input);patches.SetData(basis.Length==0?new PlanetGpuCubicPatch[1]:basis);octaves.SetData(noise.Length==0?new PlanetGpuGenerationOctave[1]:noise);
                results.SetData(new PlanetGpuGenerationResult[count]);
            }catch{ReleaseBuffers();throw;}
        }
        private void ReleaseBuffers(){tasks?.Dispose();patches?.Dispose();octaves?.Dispose();results?.Dispose();scratch?.Dispose();packedCompletions?.Dispose();}
        private void Receive(AsyncGPUReadbackRequest request,bool emergency){
            if(finished||(emergencyReadback&&!emergency)){return;}finished=true;active.Remove(this);
            try{
                bool failed=request.hasError;
                var data=failed||packedPool!=null?default:request.GetData<PlanetGpuGenerationResult>();
                var packed=failed||packedPool==null?default:request.GetData<PlanetGpuPackedCompletion>();
                if(!failed&&(packedPool==null?data.Length:packed.Length)!=count){failed=true;}
                for(int index=0;index<count;index++){
                    bool rejected=failed;PlanetGpuGenerationResult result=failed?default:packedPool==null?data[index]:packed[index].Result;
                    if(!failed&&packedPool!=null){
                        var task=expected[index];var record=packed[index].Storage;
                        rejected=result.Identity.z!=0||result.Identity.x!=task.Identity.x||result.Identity.y!=task.Identity.y||result.Identity.w!=task.NoiseRange.z||
                            !result.TryGetDispatchSerial(out uint serial)||serial!=task.NoiseRange.w||
                            !packedPool.TryAcceptGpuRecord((int)task.Identity.x,in record,task.Identity.y,task.NoiseRange.z,task.FaceRange,out _);
                    }
                    try{complete(index,result,rejected);}catch(Exception error){Debug.LogException(error);}
                }
            }finally{ReleaseBuffers();}
        }
        /// <summary>
        /// 完了callbackは取消やsource無効化後も必要。throwはqueue投入前に限り、呼出し側は未投入leaseを返せる。
        /// queue投入APIの例外では追加readbackをqueue末尾へ置き、完了までbufferを保持する。
        /// </summary>
        public static PlanetGpuGenerationDispatch Submit(ComputeShader shader,GraphicsBuffer vertices,GraphicsBuffer bounds,int n,int pool,
            PlanetGpuGenerationTask[] input,PlanetGpuCubicPatch[] basis,PlanetGpuGenerationOctave[] noise,Action<int,PlanetGpuGenerationResult,bool> complete,PlanetTerrainVertexPool packedPool=null){
            if(shader==null||vertices==null||bounds==null||input==null||input.Length==0||input.Length>65535||basis==null||noise==null||complete==null||
                (n!=8&&n!=16)||pool<1||!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){throw new ArgumentException("Invalid or unsupported GPU generation batch");}
            if(vertices.stride!=32||(packedPool==null&&vertices.count<(long)pool*(n+1)*(n+5))||bounds.stride!=16||bounds.count<(long)pool*((n/8)*(n/8)+4*(n/8))||
                (packedPool!=null&&(input.Length>MaximumPackedBatchCells||packedPool.GridQuads!=n||packedPool.Capacity!=pool||packedPool.Words==null||packedPool.Records==null))){throw new ArgumentException("GPU generation target layout differs from the pool");}
            var unique=new HashSet<uint>();
            foreach(var task in input){if(task.Identity.x>=pool||task.Identity.z!=n||task.NoiseRange.z==0||task.NoiseRange.w==0||!unique.Add(task.Identity.x)){throw new ArgumentException("GPU generation tasks have invalid or duplicate slot ownership");}}
            int kernel=shader.FindKernel("Generate");
            int packKernel=packedPool==null?-1:shader.FindKernel("Pack");
            var job=new PlanetGpuGenerationDispatch(input,basis,noise,complete,packedPool,n);
            var command=new CommandBuffer{name="VG Generate terrain batch"};
            try{
                command.SetComputeBufferParam(shader,kernel,"_Tasks",job.tasks);command.SetComputeBufferParam(shader,kernel,"_Patches",job.patches);command.SetComputeBufferParam(shader,kernel,"_Octaves",job.octaves);
                command.SetComputeBufferParam(shader,kernel,"_Vertices",job.scratch??vertices);command.SetComputeBufferParam(shader,kernel,"_ClusterBounds",bounds);command.SetComputeBufferParam(shader,kernel,"_Results",job.results);
                command.SetComputeIntParam(shader,"_TaskCount",input.Length);command.SetComputeIntParam(shader,"_PatchCount",basis.Length);command.SetComputeIntParam(shader,"_OctaveCount",noise.Length);command.SetComputeIntParam(shader,"_PoolSlots",pool);command.SetComputeIntParam(shader,"_GridQuads",n);
                command.SetComputeIntParam(shader,"_CompactOutput",packedPool==null?0:1);command.SetComputeIntParam(shader,"_OutputVertexSlots",packedPool==null?pool:input.Length);
                command.DispatchCompute(shader,kernel,input.Length,1,1);
                if(packedPool!=null){
                    command.SetComputeBufferParam(shader,packKernel,"_Tasks",job.tasks);command.SetComputeBufferParam(shader,packKernel,"_Vertices",job.scratch);
                    command.SetComputeBufferParam(shader,packKernel,"_ClusterBounds",bounds);command.SetComputeBufferParam(shader,packKernel,"_Results",job.results);
                    command.SetComputeBufferParam(shader,packKernel,"_PackedWords",packedPool.Words);command.SetComputeBufferParam(shader,packKernel,"_Storage",packedPool.Records);command.SetComputeBufferParam(shader,packKernel,"_Completions",job.packedCompletions);
                    command.DispatchCompute(shader,packKernel,input.Length,1,1);
                }
                command.RequestAsyncReadback(job.packedCompletions??job.results,request=>job.Receive(request,false));
            }catch{command.Release();job.ReleaseBuffers();throw;}
            active.Add(job);
            try{Graphics.ExecuteCommandBuffer(command);}
            catch(Exception error){
                job.SubmissionError=error.ToString();job.emergencyReadback=true;
                try{AsyncGPUReadback.Request(job.packedCompletions??job.results,request=>job.Receive(request,true));}
                catch(Exception readbackError){
                    // 書込み完了を証明できない資源は解放しない。親を残し、復旧が必要なエラーを明示する。
                    job.SubmissionError+="; completion readback could not be queued: "+readbackError;Debug.LogError(job.SubmissionError);
                }
            }finally{command.Release();}
            return job;
        }
    }
}
