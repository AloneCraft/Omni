using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    /// <summary>同じ準備済みregular meshを、毎回のimmutable view作成と常駐poolの再利用で比較する。</summary>
    internal static class ConnectedPreparedPerformance{
        [Serializable] private sealed class Timing{
            public int samples;public double medianMs,p95Ms;
            internal Timing(List<double> values){samples=values.Count;if(samples==0){return;}values.Sort();medianMs=values[samples/2];p95Ms=values[Math.Min(samples-1,(int)Math.Ceiling(samples*.95)-1)];}
        }
        [Serializable] private sealed class Report{
            public string scope,device,api,gpuTimingReason;
            public int differentPixels,foregroundPixels,canonicalVertices;
            public long immutableGeometryBytes,pooledGeometryBytes,pooledUniqueGpuBufferBytes;
            public Timing coldPooledCreationCpu,reusedPooledPublicationCpu,immutableCameraCpu,pooledCameraCpu,immutableCameraGpu,pooledCameraGpu;
        }
        private sealed class Bundle:IDisposable{
            internal GraphicsBuffer Attributes,Bounds;
            internal VirtualGeometryConnectedPool Pool;
            internal VirtualGeometryConnectedPool.Frame Frame;
            internal VirtualGeometryConnectedPool.Lease Lease;
            internal VirtualGeometryGpuPage[] Pages;
            public void Dispose(){
                if(Pool!=null){var receipt=AsyncGPUReadback.Request(Attributes);receipt.WaitForCompletion();Assert.That(receipt.hasError,Is.False,"An incomplete GPU receipt cannot authorize pool release.");Lease?.Dispose();Pool.Dispose();}
                Attributes?.Dispose();Bounds?.Dispose();
            }
        }
        internal static IEnumerator Measure(Camera camera,RenderTexture target,Material material,VirtualGeometrySharedVertexPool immutablePool,VirtualGeometrySharedGpuView immutableView,
            L.Vector3 origin,VirtualGeometrySharedAttribute[] attributes,VirtualGeometrySharedGpuPart[] parts,VirtualGeometryPage[] topologies,List<Vector3> positions,Color32[] expected,Action<bool> selectPooled,string directory){
            Assert.That(parts.Length,Is.EqualTo(2));int count=parts[1].VertexBase-parts[0].VertexBase;
            Assert.That(attributes.Length,Is.EqualTo(count*2));
            var occurrence=new Dictionary<uint,int>();foreach(var vertex in attributes){occurrence.TryGetValue(vertex.PositionSlot,out int uses);occurrence[vertex.PositionSlot]=uses+1;}
            var domain=new Guid("4b074341-c74f-4ae9-9f61-13d680037234");var regions=new VirtualGeometryConnectedRegion[2];var payload=new VirtualGeometryPackedVertex[2][];int boundaryCount=0;
            foreach(var pair in occurrence){if(pair.Value>1){boundaryCount++;}}
            for(int side=0;side<2;side++){
                payload[side]=new VirtualGeometryPackedVertex[count];var connections=new List<VirtualGeometryVertexConnection>();
                for(int vertex=0;vertex<count;vertex++){
                    int at=parts[side].VertexBase+vertex;var attribute=attributes[at];payload[side][vertex]=new VirtualGeometryPackedVertex(positions[at],attribute.Normal,attribute.Uv);
                    if(occurrence[attribute.PositionSlot]<=1){continue;}var absolute=immutablePool.Position(attribute.PositionSlot);
                    var canonical=new VirtualGeometrySharedVertex(new VirtualGeometrySharedVertexId(domain,attribute.PositionSlot),1,in absolute);
                    connections.Add(new VirtualGeometryVertexConnection(vertex,in canonical,attribute.Normal,attribute.Uv));
                }
                regions[side]=new VirtualGeometryConnectedRegion(side,topologies[side],topologies[side],connections.ToArray(),parts[side].Indices,0);
            }
            var cut=new VirtualGeometryConnectedCut(1,new[]{0,1},regions);
            Bundle Create(){
                var bundle=new Bundle();
                try{
                    bundle.Attributes=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count*2*4,4);bundle.Bounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,2,16);bundle.Bounds.SetData(new[]{new Vector4(0,0,0,4),new Vector4(0,0,0,4)});
                    bundle.Pool=new VirtualGeometryConnectedPool(2,count,bundle.Attributes,bundle.Bounds,1,()=>1,boundaryCount);
                    for(int side=0;side<2;side++){bundle.Pool.Upload(side,0,payload[side],0,count);}
                    bundle.Lease=bundle.Pool.Acquire(cut);bundle.Frame=bundle.Pool.PrepareFrame(in origin,null);Assert.That(bundle.Frame,Is.Not.Null);Assert.That(bundle.Frame.Prepare(bundle.Lease,int.MaxValue),Is.True);
                    bundle.Pool.Apply(bundle.Lease,group=>group,group=>payload[group]);bundle.Pages=new[]{bundle.Pool.Page(topologies[0],topologies[0]),bundle.Pool.Page(topologies[1],topologies[1])};return bundle;
                }catch{bundle.Dispose();throw;}
            }
            double Elapsed(long start)=>(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
            var cold=new List<double>();var reuse=new List<double>();
            for(int sample=0;sample<20;sample++){long start=Stopwatch.GetTimestamp();using(var bundle=Create()){double duration=Elapsed(start);if(sample>=4){cold.Add(duration);}}}
            Bundle live=null;ConnectedPoolGpuTests.Provider provider=null;
            var cpu=new[]{new List<double>(),new List<double>()};var gpu=new[]{new List<double>(),new List<double>()};
            var samplers=new[]{UnityEngine.Profiling.CustomSampler.Create("ConnectedImmutableCamera",true),UnityEngine.Profiling.CustomSampler.Create("ConnectedPooledCamera",true)};
            var recorders=Array.ConvertAll(samplers,s=>s.GetRecorder());foreach(var recorder in recorders){recorder.enabled=true;}
            var commands=new CommandBuffer{name="Connected pool performance"};
            try{
                live=Create();
                for(int sample=0;sample<20;sample++){
                    long start=Stopwatch.GetTimestamp();using(var lease=live.Pool.Acquire(cut)){
                        var frame=live.Pool.PrepareFrame(in origin,live.Frame);Assert.That(frame,Is.SameAs(live.Frame));Assert.That(frame.Prepare(lease,int.MaxValue),Is.True);
                        live.Pool.Apply(lease,group=>group,group=>payload[group]);for(int side=0;side<2;side++){live.Pool.Page(topologies[side],topologies[side]);}
                        double duration=Elapsed(start);if(sample>=4){reuse.Add(duration);}
                    }
                }
                provider=new ConnectedPoolGpuTests.Provider{Material=material,Frame=live.Frame,Pages=live.Pages,LocalOrigins=new[]{Vector3.zero,Vector3.zero},VerticesPerSlot=count};
                provider.Parts.Add(new ConnectedPoolGpuTests.Provider.Part(provider,0));provider.Parts.Add(new ConnectedPoolGpuTests.Provider.Part(provider,1));VirtualGeometryDrawableProviders.Add(provider);
                for(int iteration=0;iteration<44;iteration++){for(int phase=0;phase<2;phase++){
                    int mode=(iteration+phase)%2;selectPooled(mode==1);provider.Camera=mode==1?camera:null;
                    commands.Clear();commands.BeginSample(samplers[mode]);long start=Stopwatch.GetTimestamp();Graphics.ExecuteCommandBuffer(commands);
                    RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});commands.Clear();commands.EndSample(samplers[mode]);Graphics.ExecuteCommandBuffer(commands);GL.Flush();
                    if(iteration>=12){cpu[mode].Add(Elapsed(start));}yield return null;
                    if(iteration>=12&&SystemInfo.supportsGpuRecorder){for(int modeIndex=0;modeIndex<2;modeIndex++){if(recorders[modeIndex].gpuSampleBlockCount==1&&recorders[modeIndex].gpuElapsedNanoseconds>0){gpu[modeIndex].Add(recorders[modeIndex].gpuElapsedNanoseconds/1e6);}}}
                }}
                selectPooled(true);provider.Camera=camera;RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});GL.Flush();yield return null;
                var prior=RenderTexture.active;var image=new Texture2D(target.width,target.height,TextureFormat.RGBA32,false,true);int different=0,foreground=0;
                try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);image.Apply();var pixels=image.GetPixels32();File.WriteAllBytes(directory+"/pooled-vg.png",image.EncodeToPNG());for(int i=0;i<pixels.Length;i++){if(pixels[i].r>100){foreground++;}if(!pixels[i].Equals(expected[i])){different++;}}}
                finally{RenderTexture.active=prior;UnityEngine.Object.DestroyImmediate(image);}
                Assert.That(provider.Draws,Is.GreaterThan(0));Assert.That(foreground,Is.GreaterThan(9000));Assert.That(different,Is.Zero);
                var buffers=new HashSet<GraphicsBuffer>{live.Attributes,live.Bounds,live.Pool.LocalPositions,live.Frame.Positions};long batchBytes=0;var uniquePages=new HashSet<VirtualGeometryGpuPage>();
                foreach(var page in live.Pages){if(!uniquePages.Add(page)){continue;}batchBytes+=page.BatchBytes;foreach(var buffer in new[]{page.VertexBuffer,page.IndexBuffer,page.ClusterBuffer,page.NodeBuffer,page.GroupLinkBuffer,page.LevelNodeBuffer,page.ChunkBuffer,page.LevelStartBuffer,page.MaterialRangeBuffer,page.PageResidencyBuffer,page.PageTableBuffer,page.LegacyDebugBuffer,page.ArgumentsBuffer}){if(buffer!=null&&buffer.IsValid()){buffers.Add(buffer);}}}
                long owned=batchBytes;foreach(var buffer in buffers){owned+=(long)buffer.count*buffer.stride;}
                long geometry=(long)live.Attributes.count*4+(long)live.Pool.LocalPositions.count*4+live.Pool.AllocatedCanonicalBytes+live.Pool.AllocatedTemplateIndexBytes;
                var report=new Report{scope="Editor; 2 identical 8x8 regular regions; 128x128; existing compact immutable view versus format4 resident pool; same material, indices, positions and attributes; cold creation and prepared publication reuse are distinct operations; 4 warmups +16 CPU samples and 12 warmup +32 alternating camera pairs; screenshots excluded",
                    device=SystemInfo.graphicsDeviceName,api=SystemInfo.graphicsDeviceType.ToString(),differentPixels=different,foregroundPixels=foreground,canonicalVertices=boundaryCount,
                    immutableGeometryBytes=immutableView.GeometryBytes,pooledGeometryBytes=geometry,pooledUniqueGpuBufferBytes=owned,coldPooledCreationCpu=new Timing(cold),reusedPooledPublicationCpu=new Timing(reuse),immutableCameraCpu=new Timing(cpu[0]),pooledCameraCpu=new Timing(cpu[1]),immutableCameraGpu=new Timing(gpu[0]),pooledCameraGpu=new Timing(gpu[1]),
                    gpuTimingReason=gpu[0].Count>0&&gpu[1].Count>0?"CustomSampler GPU timestamps across complete camera render requests; includes camera overhead":"Unavailable; CPU submit durations are not GPU durations"};
                File.WriteAllText(directory+"/pooled-timings.json",JsonUtility.ToJson(report,true));
            }finally{
                if(provider!=null){VirtualGeometryDrawableProviders.Remove(provider);}selectPooled(false);commands.Dispose();foreach(var recorder in recorders){recorder.enabled=false;}live?.Dispose();
            }
        }
    }
}
