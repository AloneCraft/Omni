using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using VirtualizedGeometry;
namespace VirtualGeometry.World{
    public sealed partial class PlanetMeshGeometrySource{
        /// <summary>明示指定のみ。providerの基底準備Taskも、完了後に共通数値Jobへ接続する。</summary>
        private PlanetCpuBuildBackend cpuBuildBackend;
        public PlanetCpuBuildBackend CpuBuildBackend{get=>this.cpuBuildBackend;set{if(value==this.cpuBuildBackend)return;this.cpuBuildBackend=value;this.epoch++;this.PumpNativeReads();}}
        private sealed class NativeRead{
            public int Epoch;public PlanetCellFrame Frame;public double[] Height,Shading;public double[] RentedHeight,RentedShading;public CancellationTokenSource Cancellation;public PlanetCellNativeBuild Lease;
            public Task<PlanetNativeHeightInputs> Preparation;public PlanetNativeHeightInputs Noise;public bool Burst;
            public readonly TaskCompletionSource<VirtualGeometryPagePayload> Completion=new TaskCompletionSource<VirtualGeometryPagePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        private readonly List<NativeRead> nativeReads=new List<NativeRead>();
        private readonly List<NativeRead> pumpSnapshot=new List<NativeRead>();
        private bool pumping;
        /// <summary>高さの配列を貸し出して始めたプロバイダー経路の読み取りの数(試験用)。</summary>
        internal int ProviderReadsRented{get;private set;}
        private Task<VirtualGeometryPagePayload> ReadNative(in PlanetCellFrame frame,double[] height,double[] shading,CancellationTokenSource cancellation,bool ownsRing){
            var read=new NativeRead{Epoch=this.epoch,Frame=frame,Height=height,Shading=shading,RentedHeight=ownsRing?height:null,RentedShading=ownsRing?shading:null,Cancellation=cancellation,Burst=this.CpuBuildBackend==PlanetCpuBuildBackend.Jobs};this.nativeReads.Add(read);PlanetCellNativeBuild.RegisterPump(this.PumpNativeReads);this.PumpNativeReads();return read.Completion.Task;
        }
        private Task<VirtualGeometryPagePayload> ReadNativeProvider(PlanetCellFrame frame,CancellationTokenSource cancellation){
            // 高さの配列(Cell ごとに約 36 KB を 1〜2 本)は、PlanetCellNativeBuild を作るまでの間だけ必要なので、借りて返す。
            double[] rentedHeight=RentBuffer(this.ringScratch.Length),rentedShading=this.heights is IPlanetShadingHeightProvider?RentBuffer(this.shadeScratch.Length):null;this.ProviderReadsRented++;
            var read=new NativeRead{Epoch=this.epoch,Frame=frame,RentedHeight=rentedHeight,RentedShading=rentedShading,Cancellation=cancellation,Burst=this.CpuBuildBackend==PlanetCpuBuildBackend.Jobs};var token=cancellation.Token;double spacing=this.Quad(frame.Key.Level);
            read.Preparation=Task.Run(()=>{token.ThrowIfCancellationRequested();var builder=workerBuilder??(workerBuilder=new PlanetCellMeshBuilder(64));return builder.PrepareNativeInputs(in frame,this.radius,this.heights,spacing,token,rentedHeight,rentedShading);},token);
            this.nativeReads.Add(read);PlanetCellNativeBuild.RegisterPump(this.PumpNativeReads);this.PumpNativeReads();return read.Completion.Task;
        }
        private void PumpNativeReads(){
            // 毎フレーム呼ばれるので、一覧の写しは使い回す。入れ子で呼ばれたときだけ(まれ)新しい写しを作る。
            bool nested=this.pumping;var snapshot=nested?new List<NativeRead>(this.nativeReads):this.pumpSnapshot;
            if(!nested){snapshot.Clear();snapshot.AddRange(this.nativeReads);this.pumping=true;}
            try{
            for(int pumpIndex=0;pumpIndex<snapshot.Count;pumpIndex++){var read=snapshot[pumpIndex];
                bool terminal=false;
                try{
                    if(this.disposed||read.Epoch!=this.epoch||read.Cancellation.IsCancellationRequested||read.Lease!=null&&read.Lease.IsDisposed){read.Cancellation.Cancel();read.Lease?.Retire();read.Completion.TrySetCanceled();if(read.Preparation!=null&&!read.Preparation.IsCompleted)continue;if(read.Preparation?.IsFaulted==true)_=read.Preparation.Exception;terminal=true;continue;}
                    if(read.Preparation!=null){
                        if(!read.Preparation.IsCompleted)continue;
                        read.Noise=read.Preparation.GetAwaiter().GetResult();read.Preparation=null;
                        if(read.Noise==null)throw new InvalidOperationException("Native provider snapshot unavailable");read.Height=read.Noise.Heights;read.Shading=read.Noise.Shading;
                    }
                    if(read.Lease==null&&PlanetCellNativeBuild.CanAllocate){float quad=this.Quad(read.Frame.Key.Level);PlanetCellSelector.FaceRange(in read.Frame.Key,out float s,out float t,out float size);read.Lease=new PlanetCellNativeBuild(in read.Frame,64,this.radius,read.Height,read.Shading??Array.Empty<double>(),quad*2,new Vector4(s,t,size,0),read.Burst,read.Noise);this.ReleaseRented(read);read.Height=null;read.Shading=null;read.Noise=null;}
                    if(read.Lease!=null&&read.Lease.IsCompleted){
                        if(read.Lease.TryCollect(out var vertices,out var result)&&result.Ok!=0)read.Completion.TrySetResult(new VirtualGeometryPagePayload(vertices,Array.Empty<uint>()));
                        else read.Completion.TrySetException(new InvalidOperationException("Native geometry input invalid"));
                        read.Lease.Dispose();terminal=true;
                    }
                }catch(Exception error){read.Lease?.Retire();read.Completion.TrySetException(error);terminal=true;}
                finally{if(terminal){read.Cancellation.Dispose();if(read.Preparation==null||read.Preparation.IsCompleted){this.ReleaseRented(read);}read.Height=null;read.Shading=null;read.Noise=null;read.Preparation=null;this.nativeReads.Remove(read);}}
            }
            }finally{if(!nested){this.pumping=false;snapshot.Clear();}}
            if(this.nativeReads.Count==0)PlanetCellNativeBuild.UnregisterPump(this.PumpNativeReads);
        }
    }
}
