using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>pool再構築で旧bufferを保持し、生成と読取りの最後の完了でだけ解放する。</summary>
    public sealed class PlanetGpuPoolBufferRetentionTests{
        [TestCase(true)] [TestCase(false)]
        public void WritersAndReadersMustBothFinishBeforeRetirementReleasesBuffers(bool writerFirst){
            var owner=new PlanetGpuGenerationLeases(2,9);Assert.That(owner.TryBegin(1,7,false,false,out var writer),Is.True);
            Assert.That(owner.TryRetainBuffers(out var first),Is.True);Assert.That(owner.TryRetainBuffers(out var second),Is.True);
            int releases=0;owner.Retire(()=>releases++);Assert.That(owner.TryRetainBuffers(out _),Is.False);
            if(writerFirst){Assert.That(owner.FailedAfterFence(in writer,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Released));}
            first.Dispose();first.Dispose();Assert.That(owner.RetainedBufferReaders,Is.EqualTo(1));Assert.That(releases,Is.Zero);
            second.Dispose();Assert.That(owner.RetainedBufferReaders,Is.Zero);Assert.That(releases,Is.EqualTo(writerFirst?1:0));
            if(!writerFirst){Assert.That(owner.FailedAfterFence(in writer,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Released));}
            Assert.That(owner.CanDisposeRetiredBuffers,Is.True);Assert.That(releases,Is.EqualTo(1));
            second.Dispose();Assert.That(owner.FailedAfterFence(in writer,7,9,false),Is.EqualTo(PlanetGpuGenerationCompletion.Ignored));Assert.That(releases,Is.EqualTo(1));
        }
        [Test] public void ReturnedRetentionDoesNotRetireAnActiveOwner(){
            var owner=new PlanetGpuGenerationLeases(1,9);Assert.That(owner.TryRetainBuffers(out var token),Is.True);token.Dispose();
            Assert.That(owner.RetainedBufferReaders,Is.Zero);Assert.That(owner.CanDisposeRetiredBuffers,Is.False);Assert.That(owner.TryBegin(0,1,false,false,out _),Is.True);
        }
        [TestCase(false)] [TestCase(true)]
        public void RealLayerRebuildKeepsOldBuffersAndOldTokenCannotDisposeNewPool(bool packed){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Native terrain buffers unavailable");}
            var go=new GameObject("VG pool buffer retention");IDisposable oldToken=null,newToken=null;
            try{
                go.SetActive(false);var source=go.AddComponent<PlanetHeightTerrainSource>();
                typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,128);
                typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,0);
                source.GridQuads=8;source.Configure(PlanetZeroHeightProvider.Instance,128,14,4);source.IndexedTerrain=true;source.ExactTerrainSlots=32;source.PackedTerrain=packed;go.SetActive(true);
                var oldVertices=source.PoolVertices;var oldBounds=source.ClusterBounds;var oldWords=source.TerrainStorageWords;var oldRecords=source.TerrainStorageRecords;
                Assert.That(source.TryRetainPoolBuffers(out oldToken),Is.True);
                typeof(PlanetLayerSource).GetMethod("Rebuild",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);
                var newVertices=source.PoolVertices;var newBounds=source.ClusterBounds;
                Assert.That(newVertices,Is.Not.SameAs(oldVertices));Assert.That(oldVertices.IsValid(),Is.True);Assert.That(oldBounds.IsValid(),Is.True);
                if(packed){Assert.That(oldWords.IsValid(),Is.True);Assert.That(oldRecords.IsValid(),Is.True);oldWords.GetData(new uint[4],0,0,4);}
                else{oldVertices.GetData(new VirtualGeometryPackedVertex[1],0,0,1);}
                Assert.That(source.TryRetainPoolBuffers(out newToken),Is.True);oldToken.Dispose();oldToken.Dispose();
                Assert.That(oldVertices.IsValid(),Is.False);Assert.That(oldBounds.IsValid(),Is.False);Assert.That(newVertices.IsValid(),Is.True);Assert.That(newBounds.IsValid(),Is.True);
                if(packed){Assert.That(oldWords.IsValid(),Is.False);Assert.That(oldRecords.IsValid(),Is.False);}
                UnityEngine.Object.DestroyImmediate(go);Assert.That(newVertices.IsValid(),Is.True);Assert.That(newBounds.IsValid(),Is.True);
                newToken.Dispose();Assert.That(newVertices.IsValid(),Is.False);Assert.That(newBounds.IsValid(),Is.False);
            }finally{newToken?.Dispose();oldToken?.Dispose();if(go!=null){UnityEngine.Object.DestroyImmediate(go);}}
        }
    }
}
