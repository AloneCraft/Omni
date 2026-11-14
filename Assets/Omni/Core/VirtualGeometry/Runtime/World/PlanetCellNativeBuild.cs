using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using VirtualizedGeometry;
namespace VirtualGeometry.World{
    /// <summary>1 CellのNative入出力とhandleの所有者。通常回収は完了確認後、取消はRetireへ渡す。</summary>
    public sealed class PlanetCellNativeBuild:IDisposable{
        private PlanetCellBurstJob job;private JobHandle handle;private bool scheduled,disposed,retired;
        private readonly long bytes;
        private static readonly HashSet<Action> pumps=new HashSet<Action>();
        public static void RegisterPump(Action pump)=>pumps.Add(pump);
        public static void UnregisterPump(Action pump)=>pumps.Remove(pump);
        private static readonly HashSet<PlanetCellNativeBuild> owners=new HashSet<PlanetCellNativeBuild>();
        public static long AllocatedBytes{get;private set;}
        public static int OwnerCount=>owners.Count;
        public static long PeakPayloadBytes{get;private set;}
        public static void ResetPeak(){if(owners.Count!=0)throw new InvalidOperationException("Cannot reset active Native allocation peak");PeakPayloadBytes=0;}
        public const long MemoryLimit=16L*1024*1024;
        public const int RequestLimit=24;
        public static bool PlatformSupported=>Application.platform==RuntimePlatform.WindowsEditor||Application.platform==RuntimePlatform.WindowsPlayer;
        public static bool CanAllocate=>owners.Count<RequestLimit&&AllocatedBytes<MemoryLimit-1024*1024;
        public bool IsCompleted=>!this.disposed&&this.scheduled&&this.handle.IsCompleted;
        public bool IsDisposed=>this.disposed;
        public PlanetCellNativeBuild(in PlanetCellFrame frame,int quads,double radius,ReadOnlySpan<double> heights,ReadOnlySpan<double> shading,float skirt,Vector4 faceRange,bool burst=true,PlanetNativeHeightInputs noise=null){
            using var measure=PlanetTerrainGenerationMarkers.InputCopySchedule.Auto();
            if(quads!=8&&quads!=16&&quads!=64)throw new ArgumentOutOfRangeException(nameof(quads));int ring=quads+3,count=ring*ring;
            if(heights.Length!=count||(shading.Length!=0&&shading.Length!=count))throw new ArgumentException("Ring dimensions mismatch");
            if(noise!=null){
                if(noise.Layers==null||noise.Octaves==null||noise.Layers.Length>128||noise.Octaves.Length>256)throw new ArgumentException("Noise snapshot dimensions invalid");
                foreach(var layer in noise.Layers)if(!(layer.Radius>0)||!double.IsFinite(layer.Radius)||layer.Start<0||layer.Count<0||layer.Start>noise.Octaves.Length-layer.Count||(layer.AffectsShading!=0&&layer.AffectsShading!=1))throw new ArgumentException("Noise layer invalid");
                foreach(var octave in noise.Octaves)if(!(octave.Inverse>0)||!double.IsFinite(octave.Inverse)||!(octave.Amplitude>=0)||!double.IsFinite(octave.Amplitude))throw new ArgumentException("Noise octave invalid");
            }
            if(!CanAllocate)throw new InvalidOperationException("Native terrain budget exhausted");
            var f=PlanetCellBuildFrame.Capture(in frame);int vertexCount=(quads+1)*(quads+1)+4*(quads+1);
            this.bytes=14L*count*8+2L*ring*8+vertexCount*32+64+(noise==null?0:24L*(noise.Layers.Length+noise.Octaves.Length));
            if(AllocatedBytes+this.bytes>MemoryLimit)throw new InvalidOperationException("Native terrain byte budget exhausted");
            try{
                ref var k=ref this.job.Kernel;k.cellQuads=quads;k.side=quads+1;k.ring=ring;
                k.px=New(count);k.py=New(count);k.pz=New(count);k.nx=New(count);k.ny=New(count);k.nz=New(count);k.sx=New(count);k.sy=New(count);k.sz=New(count);k.rx=New(count);k.ry=New(count);k.rz=New(count);k.heightScratch=New(count);k.shadingScratch=New(count);k.offsetU=New(ring);k.offsetV=New(ring);
                using(PlanetTerrainGenerationMarkers.NativeCopy.Auto())for(int i=0;i<count;i++){k.heightScratch[i]=heights[i];if(shading.Length!=0)k.shadingScratch[i]=shading[i];}
                k.NoiseLayers=new NativeArray<PlanetHeightNoiseLayer>(noise?.Layers??Array.Empty<PlanetHeightNoiseLayer>(),Allocator.Persistent);
                k.NoiseOctaves=new NativeArray<PlanetHeightNoiseOctave>(noise?.Octaves??Array.Empty<PlanetHeightNoiseOctave>(),Allocator.Persistent);
                double angle=Math.PI*.5*Math.Pow(2,-frame.Key.Level)/quads,half=quads*.5;
                for(int i=0;i<ring;i++){k.offsetU[i]=PlanetCellMeshBuilder.TangentOffset(f.X0,(i-1-half)*angle);k.offsetV[i]=PlanetCellMeshBuilder.TangentOffset(f.Y0,(i-1-half)*angle);}
                this.job.Frame=f;this.job.Radius=radius;this.job.Skirt=skirt;this.job.FaceRange=faceRange;this.job.HasShading=shading.Length!=0;
                this.job.Vertices=new NativeArray<VirtualGeometryPackedVertex>(vertexCount,Allocator.Persistent);this.job.Result=new NativeArray<PlanetCellNativeResult>(1,Allocator.Persistent);
                using(PlanetTerrainGenerationMarkers.Schedule.Auto()){
                    this.handle=burst?this.job.Schedule():new PlanetCellManagedJob{Job=this.job}.Schedule();this.scheduled=true;
                    this.handle=new PlanetCellManagedBoundsJob{Vertices=this.job.Vertices,Result=this.job.Result}.Schedule(this.handle);
                }
                owners.Add(this);AllocatedBytes+=this.bytes;PeakPayloadBytes=Math.Max(PeakPayloadBytes,AllocatedBytes);
            }catch{if(this.scheduled)this.handle.Complete();this.DisposeArrays();throw;}
        }
        private static NativeArray<double> New(int count)=>new NativeArray<double>(count,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
        public bool TryCollect(out VirtualGeometryPackedVertex[] vertices,out PlanetCellNativeResult result,VirtualGeometryPackedVertex[] reuse=null){
            using var measure=PlanetTerrainGenerationMarkers.Recover.Auto();
            vertices=null;result=default;if(!this.IsCompleted)return false;this.handle.Complete();result=this.job.Result[0];
            if(result.Ok!=0){
                vertices=reuse!=null&&reuse.Length==this.job.Vertices.Length?reuse:new VirtualGeometryPackedVertex[this.job.Vertices.Length];using(PlanetTerrainGenerationMarkers.RecoverCopy.Auto())this.job.Vertices.CopyTo(vertices);
            }return true;
        }
        public void Retire(){if(!this.disposed)this.retired=true;}
        public static void PumpRetired(){if(pumps.Count==0&&owners.Count==0)return;foreach(var pump in new List<Action>(pumps))pump();foreach(var owner in new List<PlanetCellNativeBuild>(owners)){if(owner.retired&&owner.IsCompleted)owner.Dispose();}}
        public static void CompleteAll(){foreach(var owner in new List<PlanetCellNativeBuild>(owners))owner.Dispose();}
        public void Dispose(){if(this.disposed)return;if(this.scheduled)this.handle.Complete();this.disposed=true;this.DisposeArrays();if(owners.Remove(this))AllocatedBytes-=this.bytes;}
        private static void Free(ref NativeArray<double> a){if(a.IsCreated)a.Dispose();a=default;}
        private void DisposeArrays(){
            if(this.job.Kernel.NoiseLayers.IsCreated)this.job.Kernel.NoiseLayers.Dispose();if(this.job.Kernel.NoiseOctaves.IsCreated)this.job.Kernel.NoiseOctaves.Dispose();
            var k=this.job.Kernel;Free(ref k.px);Free(ref k.py);Free(ref k.pz);Free(ref k.nx);Free(ref k.ny);Free(ref k.nz);Free(ref k.sx);Free(ref k.sy);Free(ref k.sz);Free(ref k.rx);Free(ref k.ry);Free(ref k.rz);Free(ref k.heightScratch);Free(ref k.shadingScratch);Free(ref k.offsetU);Free(ref k.offsetV);this.job.Kernel=k;
            if(this.job.Vertices.IsCreated)this.job.Vertices.Dispose();if(this.job.Result.IsCreated)this.job.Result.Dispose();
        }
    }
    // Burst側のsqrtへ丸めを変えず、元のCPU式を依存Jobで完了させる。
    internal struct PlanetCellManagedBoundsJob:IJob{
        [ReadOnly]public NativeArray<VirtualGeometryPackedVertex> Vertices;
        public NativeArray<PlanetCellNativeResult> Result;
        public void Execute(){
            var result=this.Result[0];if(result.Ok==0)return;
            using var measure=PlanetTerrainGenerationMarkers.RecoverBounds.Auto();
            Vector3 low=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue),high=new Vector3(float.MinValue,float.MinValue,float.MinValue);
            foreach(var vertex in this.Vertices){low=Vector3.Min(low,vertex.Position);high=Vector3.Max(high,vertex.Position);}
            Vector3 middle=(low+high)*.5f;result.Bounds=new Vector4(middle.x,middle.y,middle.z,((high-low)*.5f).magnitude);this.Result[0]=result;
        }
    }
}
