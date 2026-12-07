using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>実Editorでpool・CPU接地・サイズ変更を確認する。オフラインでは実行しない。</summary>
    public sealed class PlanetGridGrainGpuTests{
        private sealed class PendingHeight:IPlanetCellHeightSource{
            public PlanetCellHeightStatus TryGetRingHeights(in PlanetCellKey key,float priority,double[] heights,double[] shading,out bool hasShading){hasShading=false;return PlanetCellHeightStatus.Pending;}
        }
        private static PlanetHeightTerrainSource Create(GameObject go,int n){
            go.SetActive(false);var source=go.AddComponent<PlanetHeightTerrainSource>();
            typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,16);
            typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,0);
            source.GridQuads=n;source.Configure(PlanetZeroHeightProvider.Instance,128,6,4);return source;
        }
        private static void Generate(PlanetHeightTerrainSource source){
            typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,new object[]{default(ScriptableRenderContext),new List<Camera>()});
        }
        [TestCase(8)] [TestCase(16)] [TestCase(64)]
        public void PoolVerticesAndCpuContactUseIdenticalGridPositions(int n){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("GraphicsBuffer support unavailable; native pool unverified.");}
            var go=new GameObject("VG grain pool test");
            try{
                var source=Create(go,n);source.BuildMillisecondsPerFrame=1000;go.SetActive(true);Assert.That(source.LastError,Is.Null);Assert.That(source.Selector.CellQuads,Is.EqualTo(n));Generate(source);
                var key=PlanetCellKey.Root(4);Assert.That(((IPlanetCellResidency)source).IsReady(in key),Is.True);
                var slots=(Dictionary<PlanetCellKey,int>)typeof(PlanetLayerSource).GetField("slotByKey",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(source);
                var vertices=source.ReadbackSlotVerticesForDiagnostics(slots[key]);Assert.That(vertices.Length,Is.EqualTo((n+1)*(n+5)));
                Assert.That(source.ClusterBounds.count,Is.EqualTo(source.PoolCapacity*((n/8)*(n/8)+4*(n/8))));
                var point=source.Selector.Frame(in key).Origin;var soup=new PlanetTriangleSoup();Assert.That(source.TryBuildContactTerrain(in point,.01f,0,soup),Is.True);
                // 接地のAPIは円板の外側1周も返す。rootでは複数のcube面が含まれる。
                var covered=new List<PlanetCellKey>(PlanetCellLocator.KeysAround(in point,.01f,0,source.Radius));
                Assert.That(soup.TriangleCount,Is.EqualTo(covered.Count*2*n*n));
                Assert.That(soup.Vertices.Count,Is.EqualTo(covered.Count*(n+1)*(n+1)));
                for(int c=0;c<covered.Count;c++){
                    var contactKey=covered[c];var contactFrame=source.Selector.Frame(in contactKey);
                    Assert.That(global::Omni.Logical.Vector3.TrySubtract(contactFrame.Origin,in point,out var offset),Is.True);
                    Assert.That(offset.X.TryToDouble(out double ox),Is.True);
                    Assert.That(offset.Y.TryToDouble(out double oy),Is.True);
                    Assert.That(offset.Z.TryToDouble(out double oz),Is.True);
                    var poolVertices=source.ReadbackSlotVerticesForDiagnostics(slots[contactKey]);
                    for(int i=0;i<(n+1)*(n+1);i++){
                        var actual=soup.Vertices[c*(n+1)*(n+1)+i];Vector3 expected=poolVertices[i].Position;
                        Assert.That(BitConverter.DoubleToInt64Bits(actual.X),Is.EqualTo(BitConverter.DoubleToInt64Bits(ox+expected.x)));
                        Assert.That(BitConverter.DoubleToInt64Bits(actual.Y),Is.EqualTo(BitConverter.DoubleToInt64Bits(oy+expected.y)));
                        Assert.That(BitConverter.DoubleToInt64Bits(actual.Z),Is.EqualTo(BitConverter.DoubleToInt64Bits(oz+expected.z)));
                    }
                }
            }finally{UnityEngine.Object.DestroyImmediate(go);}
        }
        [Test]
        public void StreamedHeightInputWithoutAGridContractIsRejectedExplicitly(){
            var go=new GameObject("VG grain input test");
            try{
                var source=Create(go,8);Assert.Throws<InvalidOperationException>(()=>source.CellHeights=new PendingHeight());Assert.That(source.CellHeights,Is.Null);
                source.GridQuads=64;source.CellHeights=new PendingHeight();Assert.Throws<InvalidOperationException>(()=>source.GridQuads=8);Assert.That(source.GridQuads,Is.EqualTo(64));Assert.Throws<ArgumentOutOfRangeException>(()=>source.GridQuads=32);
            }finally{UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest]
        public IEnumerator RebuildingAReadyPoolChangesTheStrideAndClearsItsCachedContact(){
            var go=new GameObject("VG grain rebuild test");
            try{
                var source=Create(go,64);source.BuildMillisecondsPerFrame=1000;go.SetActive(true);Generate(source);var key=PlanetCellKey.Root(4);var point=source.Selector.Frame(in key).Origin;var oldSoup=new PlanetTriangleSoup();Assert.That(source.TryBuildContactTerrain(in point,.01f,0,oldSoup),Is.True);
                int covered=PlanetCellLocator.KeysAround(in point,.01f,0,source.Radius).Count;
                source.GridQuads=8;yield return null;Generate(source);var newSoup=new PlanetTriangleSoup();Assert.That(source.TryBuildContactTerrain(in point,.01f,0,newSoup),Is.True);Assert.That(oldSoup.TriangleCount,Is.EqualTo(covered*8192));Assert.That(newSoup.TriangleCount,Is.EqualTo(covered*128));Assert.That(oldSoup.Vertices.Count,Is.EqualTo(covered*65*65));Assert.That(newSoup.Vertices.Count,Is.EqualTo(covered*9*9));Assert.That(source.Selector.CellQuads,Is.EqualTo(8));Assert.That(source.LastError,Is.Null);
            }finally{UnityEngine.Object.DestroyImmediate(go);}
        }
    }
}
