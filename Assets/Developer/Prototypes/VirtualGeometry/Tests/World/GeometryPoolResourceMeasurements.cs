using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    public sealed class GeometryPoolResourceMeasurements{
        private class FixedSource:IVirtualGeometryGeometrySource{
            public int Epoch=>1;public int CatalogCapacity=>65536;public IReadOnlyList<int> Roots{get;}=new[]{0,1,2,3,4,5};public VirtualGeometryPage Topology{get;}
            internal FixedSource(VirtualGeometryPage topology){Topology=topology;}
            public VirtualGeometryGeometryGroup Describe(int id)=>default;
            public IReadOnlyList<int> Inputs(int id)=>Array.Empty<int>();
            public bool Prepare(int id,float priority)=>false;
            public bool IsVisible(int id,in VirtualGeometryGeometryView frame)=>true;
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out VirtualGeometryGeometryView frame){frame=default;return false;}
            public bool TryPlace(int id,in VirtualGeometryGeometryView frame,MaterialPropertyBlock properties,out VirtualGeometryInstancePose pose){pose=default;return false;}
            public Task<VirtualGeometryPagePayload> ReadAsync(int page,CancellationToken cancellation)=>throw new InvalidOperationException("Resource creation probe does not generate mesh payloads.");
            public void Dispose(){}
        }
        private sealed class ConnectedSource:FixedSource,IVirtualGeometryConnectedMeshSource{
            internal ConnectedSource(VirtualGeometryPage topology):base(topology){}
            public bool TryPrepareCut(IReadOnlyList<int> groups,IVirtualGeometryGeometryResidency residency,Func<int,VirtualGeometryPackedVertex[]> vertices,VirtualGeometryConnectedCut previous,out VirtualGeometryConnectedCut cut){cut=null;return false;}
            public bool TrySharedFrame(in VirtualGeometryGeometryView frame,object previous,out object state,out L.Vector3 origin){state=null;origin=default;return false;}
            public bool TrySharedPlacement(int group,in VirtualGeometryGeometryView frame,object state,MaterialPropertyBlock properties,out Matrix4x4 world){world=default;return false;}
        }
        private sealed class Placement:IPlanetPlacement{
            public bool UsesProperties=>true;
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out PlanetPlacementFrame frame){frame=default;return false;}
            public bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 world,out Matrix4x4 cull,MaterialPropertyBlock properties){world=cull=default;return false;}
        }
        [Serializable] private sealed class Samples{
            public int count;public long geometryCapacityBytes,canonicalFrameBytes,meanManagedCreationAllocatedBytes,connectedCpuArrayCapacityBytes;public double creationMedianMs,creationP95Ms;
        }
        [Serializable] private sealed class Report{
            public string scope,device,api,managedAllocationStatus;public int slots,verticesPerSlot;public Samples before,after;
        }
        [Test]
        public void CompareTheSameMoonPoolCapacityBeforeAndAfterBoundarySharing(){
            if(!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("GPU resource creation receipt is unavailable.");}
            var beforeTopology=PlanarGridPage.Create();VirtualGeometryPage afterTopology;
            using(var producer=new PlanetMeshGeometrySource(PlanetZeroHeightProvider.Instance,null,null,new Placement(),1737400,30,key=>1)){afterTopology=producer.Topology;}
            Assert.That(afterTopology.Vertices.Length,Is.EqualTo(beforeTopology.Vertices.Length));
            var times=new[]{new List<double>(),new List<double>()};var allocated=new long[2];var reports=new[]{new Samples(),new Samples()};
            // 順序を交互にし、各方式2 warmup + 6 sample。解放待ちは計測範囲の外。
            for(int pair=0;pair<8;pair++){for(int phase=0;phase<2;phase++){
                int mode=(pair+phase)%2;var source=mode==0?new FixedSource(beforeTopology):new ConnectedSource(afterTopology);VirtualGeometryGeometryPool pool=null;
                long start=Stopwatch.GetTimestamp(),allocationStart=GC.GetAllocatedBytesForCurrentThread();
                try{
                    pool=new VirtualGeometryGeometryPool(source,3072,128L*1024*1024,6);
                    if(mode==1){var origin=L.Vector3.Zero;Assert.That(pool.Connected.PrepareFrame(in origin,null),Is.Not.Null);}
                    double duration=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;long bytes=GC.GetAllocatedBytesForCurrentThread()-allocationStart;
                    Assert.That(pool.Capacity,Is.EqualTo(3072),"A silently reduced pool is not an equal-capacity comparison.");
                    if(pair>=2){times[mode].Add(duration);allocated[mode]+=bytes;}
                    reports[mode].geometryCapacityBytes=pool.GeometryAllocationBytes;reports[mode].canonicalFrameBytes=pool.Connected?.AllocatedCanonicalBytes??0;
                    reports[mode].connectedCpuArrayCapacityBytes=pool.Connected?.CpuArrayCapacityBytes??0;
                }finally{pool?.Dispose();}
            }}
            for(int mode=0;mode<2;mode++){times[mode].Sort();reports[mode].count=times[mode].Count;reports[mode].creationMedianMs=times[mode][times[mode].Count/2];reports[mode].creationP95Ms=times[mode][times[mode].Count-1];reports[mode].meanManagedCreationAllocatedBytes=allocated[mode]/times[mode].Count;}
            Assert.That(reports[1].geometryCapacityBytes+reports[1].canonicalFrameBytes,Is.LessThan(reports[0].geometryCapacityBytes));
            var report=new Report{scope="Unity Editor GPU resources; same 3072 slots x4485 vertices; 65536-page catalog, 6 roots, 128 MiB CPU cache; before=independent dynamic mesh pool with original skirts, after=connected mesh pool with one canonical frame and one regular index pattern; prepared topology reused; height/mesh generation and drawing excluded; CPU creation timings are not GPU execution timings; geometry capacity is allocated buffer size, not physical VRAM residency",device=SystemInfo.graphicsDeviceName,api=SystemInfo.graphicsDeviceType.ToString(),slots=3072,verticesPerSlot=beforeTopology.Vertices.Length,before=reports[0],after=reports[1]};
            report.managedAllocationStatus=allocated[0]>0&&allocated[1]>0?"Measured per-thread allocation":"Unavailable: this runtime returned zero for the per-thread allocation counter; zero is not evidence of no allocations. connectedCpuArrayCapacityBytes counts only explicit registry/position/scratch backing arrays, excluding dictionaries, entries, payloads and metadata.";
            Directory.CreateDirectory("TestResults/MoonGenericMesh/ConnectedIntegration-20261028");File.WriteAllText("TestResults/MoonGenericMesh/ConnectedIntegration-20261028/moon-pool-resources.json",JsonUtility.ToJson(report,true));
        }
    }
}
