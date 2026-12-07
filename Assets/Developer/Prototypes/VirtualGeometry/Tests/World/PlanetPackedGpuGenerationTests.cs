using System;
using System.Collections;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using VirtualizedGeometry;
using LogicalScalar=Omni.Logical.Scalar;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetPackedGpuGenerationTests{
        private static ComputeShader Shader(){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("GPU packed generation unavailable; native verification required.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/Gpu/PlanetGpuGeneration.compute");Assert.That(shader,Is.Not.Null);return shader;
        }
        private static int Member(int cluster,int member,int n){
            int across=n/8,side=n+1,grid=across*across;
            if(cluster<grid){return ((cluster/across)*8+member/9)*side+(cluster%across)*8+member%9;}
            int local=cluster-grid,edge=local/across,t=local%across*8+member%9;
            if(member>=9){return side*side+edge*side+t;}
            return (edge==0?0:edge==2?n:t)*side+(edge==1?n:edge==3?0:t);
        }
        private static IEnumerator Check(int n,bool invalid){
            var shader=Shader();const int capacity=512;int vertices=(n+1)*(n+5),clusters=n/8*(n/8)+4*(n/8);
            Assert.That(Marshal.SizeOf<PlanetGpuPackedCompletion>(),Is.EqualTo(112));
            Assert.That(Marshal.OffsetOf<PlanetGpuPackedCompletion>(nameof(PlanetGpuPackedCompletion.Storage)).ToInt32(),Is.EqualTo(48));
            using(var pool=new PlanetTerrainVertexPool(n,capacity,6,128L*1024*1024))
            using(var dummy=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,32))
            using(var bounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity*clusters,16)){
                LogicalScalar.TryFromFloat(128,out var radius);var tasks=new PlanetGpuGenerationTask[3];var frames=new PlanetCellFrame[3];
                int[] slots={7,113,509};
                for(int i=0;i<3;i++){
                    var key=PlanetCellKey.Root(4).Child(i);Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out frames[i]),Is.True);
                    tasks[i]=PlanetGpuGenerationTask.Create(in frames[i],128,n,slots[i],31+i,1,0,0,0,invalid&&i==1?1:0,0,0,0,0,poolEpoch:83,dispatchSerial:0xfffffffdu+(uint)i);
                }
                var bad=new PlanetGpuCubicPatch{MinI=-1,MinJ=-1,MaxIExclusive=n+2,MaxJExclusive=n+2,C0=new Vector4(float.NaN,0,0,0)};
                var results=new PlanetGpuGenerationResult[3];var failures=new bool[3];int completed=0;
                var job=PlanetGpuGenerationDispatch.Submit(shader,dummy,bounds,n,capacity,tasks,new[]{bad},Array.Empty<PlanetGpuGenerationOctave>(),(index,result,failed)=>{results[index]=result;failures[index]=failed;completed++;},pool);
                Assert.That(job.ScratchVertexBytes,Is.EqualTo(3L*vertices*32));Assert.That(job.ScratchVertexBytes,Is.LessThan(capacity*(long)vertices));
                double deadline=EditorApplication.timeSinceStartup+15;
                while(completed<3&&EditorApplication.timeSinceStartup<deadline){yield return null;}
                Assert.That(completed,Is.EqualTo(3));Assert.That(job.SubmissionError,Is.Null);
                var actualBounds=new Vector4[capacity*clusters];bounds.GetData(actualBounds);
                var records=new PlanetTerrainStorageRecord[capacity];pool.Records.GetData(records);
                for(int i=0;i<3;i++){
                    if(invalid&&i==1){Assert.That(failures[i],Is.True);Assert.That(results[i].Identity.z,Is.Not.Zero);Assert.That(records[slots[i]].Control.y,Is.Zero);Assert.Throws<InvalidOperationException>(()=>pool.Readback(slots[i]));continue;}
                    Assert.That(failures[i],Is.False);Assert.That(results[i].Identity.z,Is.Zero);Assert.That(results[i].TryGetDispatchSerial(out uint serial),Is.True);Assert.That(serial,Is.EqualTo(tasks[i].NoiseRange.w));
                    var actual=pool.Readback(slots[i]);var expected=new VirtualGeometryPackedVertex[vertices];
                    Assert.That(new PlanetCellMeshBuilder(n).Build(in frames[i],128,PlanetZeroHeightProvider.Instance,1,1,tasks[i].FaceRange,expected,0,out _,out _,out _),Is.True);
                    float tolerance=pool.QuantizationPadding(slots[i])+1e-4f;
                    for(int v=0;v<vertices;v++){
                        Assert.That(Vector3.Distance(actual[v].Position,expected[v].Position),Is.LessThan(tolerance));
                        Assert.That(Vector3.Angle(actual[v].Normal,expected[v].Normal),Is.LessThan(.05f));Assert.That(actual[v].UV,Is.EqualTo(expected[v].UV));
                        Assert.That(Vector3.Distance(actual[v].Position,(Vector3)results[i].Bounds),Is.LessThanOrEqualTo(results[i].Bounds.w+1e-5f));
                    }
                    for(int c=0;c<clusters;c++){
                        Vector4 bound=actualBounds[slots[i]*clusters+c];
                        for(int member=0;member<(c<n/8*(n/8)?81:18);member++){
                            Assert.That(Vector3.Distance(actual[Member(c,member,n)].Position,(Vector3)bound),Is.LessThanOrEqualTo(bound.w+1e-5f));
                        }
                    }
                }
                for(int slot=0;slot<capacity;slot++){if(Array.IndexOf(slots,slot)<0){Assert.That(records[slot].Control.y,Is.Zero,"neighbor metadata modified");}}
                Assert.That(pool.ExactUsed,Is.Zero);Assert.That(pool.ExactCpuBytes,Is.Zero);
            }
        }
        [UnityTest] public IEnumerator EightQuadBatchUsesCompactScratchAndConservativeDecodedBounds(){yield return Check(8,false);}
        [UnityTest] public IEnumerator SixteenQuadBatchUsesCompactScratchAndConservativeDecodedBounds(){yield return Check(16,false);}
        [UnityTest] public IEnumerator OneInvalidTaskDoesNotPublishMetadataOrLoseTheOtherCompletions(){yield return Check(8,true);}
        [Test]
        public void WrongLeaseOrAddressCannotReplaceTheCpuMetadata(){
            Shader();using(var pool=new PlanetTerrainVertexPool(8,16,6,128L*1024*1024)){
                var record=new PlanetTerrainStorageRecord{Minimum=Vector4.zero,Extent=Vector4.one,FaceRange=new Vector4(0,0,1,0),Control=new Unity.Mathematics.uint4(117*3,1,4,7)};record.Extent.w=0;
                Assert.That(pool.TryAcceptGpuRecord(1,in record,4,7,record.FaceRange,out _),Is.True);
                Assert.That(pool.TryAcceptGpuRecord(1,in record,5,7,record.FaceRange,out _),Is.False);
                Assert.That(pool.TryAcceptGpuRecord(1,in record,4,8,record.FaceRange,out _),Is.False);
                record.Control.x++;Assert.That(pool.TryAcceptGpuRecord(1,in record,4,7,record.FaceRange,out _),Is.False);
                pool.Dispose();Assert.That(pool.TryAcceptGpuRecord(1,in record,4,7,record.FaceRange,out _),Is.False);
            }
        }
    }
}
