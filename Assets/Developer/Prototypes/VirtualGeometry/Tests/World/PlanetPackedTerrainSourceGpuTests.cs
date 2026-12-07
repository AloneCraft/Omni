using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>通常のHeightTerrainSourceの混合pool、接地昇格、未ready容量不足を実Editorで確認する。</summary>
    public sealed class PlanetPackedTerrainSourceGpuTests{
        private static PlanetHeightTerrainSource Create(GameObject go,int n,int exact){
            go.SetActive(false);var source=go.AddComponent<PlanetHeightTerrainSource>();
            typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,128);
            typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,0);
            source.GridQuads=n;source.IndexedTerrain=true;source.ExactTerrainSlots=exact;source.PackedTerrain=true;
            source.Configure(PlanetZeroHeightProvider.Instance,128,6,4);source.BuildMillisecondsPerFrame=1000;source.GenerationBudget=128;return source;
        }
        private static void Tick(PlanetHeightTerrainSource source){
            typeof(PlanetLayerSource).GetMethod("TouchPinned",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);
            typeof(PlanetLayerSource).GetMethod("FlushRequests",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);
            // EditModeではTime.frameCountが進まないので生成stepだけ明示的に分ける。製品の同一frame guardは変えない。
            typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,-1);
            typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,new object[]{default(ScriptableRenderContext),new List<Camera>()});
        }
        [TestCase(8)] [TestCase(16)]
        public void CpuGeneratedPackedTerrainPromotesContactToTheExactRenderedVertices(int n){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Graphics buffers unavailable; live packed terrain unverified.");}
            var go=new GameObject("VG packed source contact test");
            try{
                var source=Create(go,n,32);go.SetActive(true);Tick(source);Assert.That(source.LastError,Is.Null);
                Assert.That(source.PoolVertices.count,Is.EqualTo(1));Assert.That(source.PackedVertexStorageActive,Is.True);
                Assert.That(source.TerrainVertexStorageBytes,Is.LessThan(128L*(n+1)*(n+5)*32));
                var key=PlanetCellKey.Root(4).Child(0);var residency=(IPlanetCellResidency)source;residency.Request(in key,1);Tick(source);Assert.That(residency.IsReady(in key),Is.True);
                var point=source.Selector.Frame(in key).Origin;source.SetContactRegions(new[]{new PlanetContactRegion(in point,.0001f,1)});
                Assert.That(source.ContactRegionsReady,Is.False);
                for(int i=0;i<4&&!source.ContactRegionsReady;i++){Tick(source);}
                Assert.That(source.ContactRegionsReady,Is.True,source.PackedStorageReason);Assert.That(source.LastError,Is.Null);
                var soup=new PlanetTriangleSoup();Assert.That(source.TryBuildContactTerrain(in point,.0001f,1,soup),Is.True);
                var slots=(Dictionary<PlanetCellKey,int>)typeof(PlanetLayerSource).GetField("slotByKey",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(source);
                var covered=new List<PlanetCellKey>(PlanetCellLocator.KeysAround(in point,.0001f,1,source.Radius));
                for(int c=0;c<covered.Count;c++){
                    var cell=covered[c];var frame=source.Selector.Frame(in cell);Assert.That(global::Omni.Logical.Vector3.TrySubtract(frame.Origin,in point,out var offset),Is.True);
                    Assert.That(offset.X.TryToDouble(out double x),Is.True);Assert.That(offset.Y.TryToDouble(out double y),Is.True);Assert.That(offset.Z.TryToDouble(out double z),Is.True);
                    var rendered=source.ReadbackSlotVerticesForDiagnostics(slots[cell]);
                    for(int i=0;i<(n+1)*(n+1);i++){
                        var contact=soup.Vertices[c*(n+1)*(n+1)+i];var position=rendered[i].Position;
                        Assert.That(BitConverter.DoubleToInt64Bits(contact.X),Is.EqualTo(BitConverter.DoubleToInt64Bits(x+position.x)));
                        Assert.That(BitConverter.DoubleToInt64Bits(contact.Y),Is.EqualTo(BitConverter.DoubleToInt64Bits(y+position.y)));
                        Assert.That(BitConverter.DoubleToInt64Bits(contact.Z),Is.EqualTo(BitConverter.DoubleToInt64Bits(z+position.z)));
                    }
                }
                Assert.Throws<InvalidOperationException>(()=>source.GridQuads=64);Assert.Throws<InvalidOperationException>(()=>source.IndexedTerrain=false);
                source.PackedTerrain=false;source.IndexedTerrain=false;Assert.That(source.PackedVertexStorageActive,Is.False);Assert.That(source.PoolVertices.count,Is.EqualTo(128*(n+1)*(n+5)));
            }finally{UnityEngine.Object.DestroyImmediate(go);}
        }
        [Test]
        public void ExactCapacityPressureKeepsParentsReadyWithoutPublishingQuantizedContact(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("Graphics buffers unavailable; capacity behavior unverified.");}
            var go=new GameObject("VG packed exact capacity test");
            try{
                var source=Create(go,8,6);go.SetActive(true);Tick(source);var key=PlanetCellKey.Root(4).Child(0);
                var point=source.Selector.Frame(in key).Origin;source.SetContactRegions(new[]{new PlanetContactRegion(in point,.0001f,1)});Tick(source);Tick(source);
                Assert.That(source.ContactRegionsReady,Is.False);Assert.That(((IPlanetCellResidency)source).IsReady(in key),Is.False);
                for(int face=0;face<6;face++){var root=PlanetCellKey.Root(face);Assert.That(((IPlanetCellResidency)source).IsReady(in root),Is.True);}
                StringAssert.Contains("capacity",source.PackedStorageReason);Assert.That(source.LastError,Is.Null);
            }finally{UnityEngine.Object.DestroyImmediate(go);}
        }
    }
}
