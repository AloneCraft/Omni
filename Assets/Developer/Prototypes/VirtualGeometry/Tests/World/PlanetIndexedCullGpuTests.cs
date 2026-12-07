using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetIndexedCullGpuTests{
        [Test]
        public void UploadingASmallSelectionTouchesOnlyItsCompactRecords(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("GraphicsBuffer support unavailable; compact upload unverified.");}
            using(var batch=new PlanetIndexedBatch(8,100,5,128L*1024*1024)){
                Assert.That(batch.CellRecords.count,Is.EqualTo(5));var canaries=new PlanetClusterRecord[5];for(int i=0;i<canaries.Length;i++){canaries[i].OriginPadding=Vector4.one*17;}batch.CellRecords.SetData(canaries);
                var resident=new PlanetClusterRecord[100];resident[42].OriginPadding=new Vector4(1,2,3,0);resident[0].OriginPadding=new Vector4(4,5,6,0);resident[99].OriginPadding=new Vector4(7,8,9,0);int[] selected={42,0,99};batch.Upload(selected,3,resident);
                var actual=new PlanetClusterRecord[5];batch.CellRecords.GetData(actual);for(int i=0;i<3;i++){Assert.That(actual[i],Is.EqualTo(resident[selected[i]]));}for(int i=3;i<5;i++){Assert.That(actual[i],Is.EqualTo(canaries[i]));}
                batch.Upload(System.Array.Empty<int>(),0,resident);Assert.That(batch.SelectedCount,Is.Zero);batch.CellRecords.GetData(actual);for(int i=3;i<5;i++){Assert.That(actual[i],Is.EqualTo(canaries[i]));}
            }
        }
        [Test]
        public void PrepassCopiesThePreparedInputWithoutSharingWritableGpuResources(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("GraphicsBuffer support unavailable; prepass input copy unverified.");}
            using(var forward=new PlanetIndexedBatch(8,100,5,128L*1024*1024))
            using(var prepass=new PlanetIndexedBatch(8,100,5,128L*1024*1024)){
                int[] slots={99,0,42};var records=new PlanetClusterRecord[100];for(int i=0;i<slots.Length;i++){records[slots[i]].OriginPadding=new Vector4(i+1,i+2,i+3,0);}
                forward.Upload(slots,3,records);prepass.UploadFrom(forward);
                Assert.That(prepass.CellRecords,Is.Not.SameAs(forward.CellRecords));Assert.That(prepass.SelectedSlots,Is.Not.SameAs(forward.SelectedSlots));Assert.That(prepass.VisibleClusters,Is.Not.SameAs(forward.VisibleClusters));Assert.That(prepass.Arguments,Is.Not.SameAs(forward.Arguments));
                var actualRecords=new PlanetClusterRecord[3];var actualSlots=new int[3];prepass.CellRecords.GetData(actualRecords,0,0,3);prepass.SelectedSlots.GetData(actualSlots,0,0,3);Assert.That(actualSlots,Is.EqualTo(slots));for(int i=0;i<3;i++){Assert.That(actualRecords[i],Is.EqualTo(records[slots[i]]));}
                forward.Upload(System.Array.Empty<int>(),0,records);prepass.UploadFrom(forward);Assert.That(prepass.SelectedCount,Is.Zero);
            }
        }
        [TestCase(8,false,0,3)] [TestCase(8,true,0,1)] [TestCase(8,true,20,3)]
        [TestCase(64,false,0,3)] [TestCase(64,true,0,1)] [TestCase(64,true,20,3)]
        public void CullingWritesEveryVisibleCandidateOnceWithinItsRegion(int n,bool frustum,float padding,int visibleCells){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Compute unavailable; GPU culling not verified.");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Resources/VirtualGeometryCompute/VirtualGeometryTerrainCull.compute");
            Assert.That(shader,Is.Not.Null);
            var topology=new PlanetClusterTopology(n);int clusters=topology.ClusterCount,grid=topology.GridClusterCount;
            var selected=new uint[]{0,2,5};var records=new PlanetClusterRecord[3];
            records[0].OriginPadding=new Vector4(-10,0,0,padding);
            records[1].OriginPadding=new Vector4(0,0,0,padding);
            records[2].OriginPadding=new Vector4(10,0,0,padding);
            var bounds=new Vector4[6*clusters];for(int i=0;i<bounds.Length;i++){bounds[i]=new Vector4(0,0,0,1);}
            int capacity=selected.Length*clusters;var canaries=new uint[capacity+4];
            for(int i=0;i<canaries.Length;i++){canaries[i]=uint.MaxValue;}
            using(var slotBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,selected.Length,4))
            using(var recordBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,records.Length,64))
            using(var boundsBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,bounds.Length,16))
            using(var visible=new GraphicsBuffer(GraphicsBuffer.Target.Structured,canaries.Length,4))
            using(var arguments=new GraphicsBuffer(GraphicsBuffer.Target.Raw|GraphicsBuffer.Target.IndirectArguments,10,4)){
                slotBuffer.SetData(selected);recordBuffer.SetData(records);boundsBuffer.SetData(bounds);visible.SetData(canaries);
                arguments.SetData(new uint[]{1,999,2,3,4,5,999,6,7,8});
                int reset=shader.FindKernel("Reset"),cull=shader.FindKernel("Cull");
                shader.SetBuffer(reset,"_DrawArguments",arguments);shader.Dispatch(reset,1,1,1);
                shader.SetBuffer(cull,"_SelectedSlots",slotBuffer);shader.SetBuffer(cull,"_CellRecords",recordBuffer);
                shader.SetBuffer(cull,"_ClusterBounds",boundsBuffer);shader.SetBuffer(cull,"_VisibleClusters",visible);shader.SetBuffer(cull,"_DrawArguments",arguments);
                shader.SetInt("_SelectedCount",3);shader.SetInt("_GridClusterCount",grid);shader.SetInt("_ClustersPerCell",clusters);
                shader.SetInt("_FrustumEnabled",frustum?1:0);shader.SetFloat("_MaximumScale",1);shader.SetMatrix("_AnchorToCull",Matrix4x4.identity);
                shader.SetVectorArray("_CullPlanes",new[]{new Vector4(1,0,0,5),new Vector4(-1,0,0,5),new Vector4(0,1,0,5),new Vector4(0,-1,0,5),new Vector4(0,0,1,5),new Vector4(0,0,-1,5)});
                // 小さなXで複数行を強制し、2次元dispatchの行境界でも候補を落とさないことを検査する。
                shader.SetInt("_CullDispatchWidth",64);shader.Dispatch(cull,1,(capacity+63)/64,1);
                var args=new uint[10];arguments.GetData(args);var actual=new uint[canaries.Length];visible.GetData(actual);
                int gridCount=visibleCells*grid,skirtCount=visibleCells*(clusters-grid),skirtBase=selected.Length*grid;
                CollectionAssert.AreEqual(new uint[]{384,(uint)gridCount,0,0,0,96,(uint)skirtCount,0,0,0},args);
                var expectedGrid=new List<uint>();var expectedSkirt=new List<uint>();
                for(uint row=0;row<selected.Length;row++){
                    uint slot=selected[row];
                    if(visibleCells==1&&slot!=2){continue;}
                    for(uint cluster=0;cluster<clusters;cluster++){
                        (cluster<grid?expectedGrid:expectedSkirt).Add(row*(uint)clusters+cluster);
                    }
                }
                var actualGrid=new uint[gridCount];Array.Copy(actual,0,actualGrid,0,gridCount);
                var actualSkirt=new uint[skirtCount];Array.Copy(actual,skirtBase,actualSkirt,0,skirtCount);
                CollectionAssert.AreEquivalent(expectedGrid,actualGrid);CollectionAssert.AreEquivalent(expectedSkirt,actualSkirt);
                for(int i=gridCount;i<skirtBase;i++){Assert.That(actual[i],Is.EqualTo(uint.MaxValue),"unused grid entry "+i);}
                for(int i=skirtBase+skirtCount;i<actual.Length;i++){Assert.That(actual[i],Is.EqualTo(uint.MaxValue),"unused skirt/canary "+i);}
            }
        }
    }
}
