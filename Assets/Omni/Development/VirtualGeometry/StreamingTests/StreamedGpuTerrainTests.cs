using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using VirtualGeometry.World;
using VirtualizedGeometry;

namespace VirtualGeometry.Streaming.Tests{
    /// <summary>実packからN=8/16のpoolを生成し、GPUの形と接地へ戻ったCPUのbit一致を検証する。</summary>
    public sealed class StreamedGpuTerrainTests{
        private static void Pump(PlanetHeightTerrainSource terrain){
            // 制御した生成ステップ。EditModeのyieldを実際のrender frameとは扱わない。
            typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(terrain,-1);
            typeof(PlanetLayerSource).GetMethod("TouchPinned",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(terrain,null);
            typeof(PlanetLayerSource).GetMethod("FlushRequests",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(terrain,null);
            typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(terrain,new object[]{default(ScriptableRenderContext),new List<Camera>()});
        }
        private static IEnumerator Await(PlanetHeightTerrainSource terrain,StreamedGpuHeightInputTests.Rig rig,Func<bool> ready){
            double deadline=EditorApplication.timeSinceStartup+15;
            while(!ready()&&EditorApplication.timeSinceStartup<deadline){Pump(terrain);rig.Tick();yield return null;}
            Assert.That(ready(),Is.True,terrain.LastGpuGenerationFailure+" "+terrain.GpuGenerationReason);
            Assert.That(terrain.LastError,Is.Null);Assert.That(terrain.LastGpuGenerationFailure,Is.Null);Assert.That(terrain.GpuFailedCells,Is.Zero);
        }
        private static void CompareCpu(PlanetHeightTerrainSource terrain,in PlanetCellKey key){
            Assert.That(terrain.TryReadbackCellForDiagnostics(in key,out var actual,out var frame),Is.True);
            int n=terrain.GridQuads;float spacing=terrain.Selector.QuadArc(key.Level);var builder=new PlanetCellMeshBuilder(n);var expected=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            PlanetCellSelector.FaceRange(in key,out float s,out float t,out float size);
            Assert.That(builder.Build(in frame,terrain.Radius,terrain.Heights,spacing,terrain.Selector.SkirtDepth(key.Level),new Vector4(s,t,size,0),expected,0,out _,out _,out _),Is.True);
            double error=0;float normal=0;
            for(int index=0;index<actual.Length;index++){
                error=Math.Max(error,Vector3.Distance(actual[index].Position,expected[index].Position)/spacing);normal=Math.Max(normal,Vector3.Angle(actual[index].Normal,expected[index].Normal));
            }
            TestContext.WriteLine("streamed GPU terrain n="+n+" level="+key.Level+" maxPositionErrorQuads="+error+" maxNormalDegrees="+normal);
            Assert.That(error,Is.LessThan(.001));Assert.That(normal,Is.LessThan(.1));
        }
        private static void CompareContact(PlanetHeightTerrainSource terrain,in global::Omni.Logical.Vector3 point,int level,PlanetTriangleSoup soup){
            var covered=new List<PlanetCellKey>(PlanetCellLocator.KeysAround(in point,.001f,level,terrain.Radius));int side=terrain.GridQuads+1;
            Assert.That(soup.Vertices.Count,Is.EqualTo(covered.Count*side*side));
            for(int cell=0;cell<covered.Count;cell++){
                var key=covered[cell];Assert.That(terrain.TryReadbackCellForDiagnostics(in key,out var vertices,out var frame),Is.True);
                Assert.That(global::Omni.Logical.Vector3.TrySubtract(frame.Origin,in point,out var offset),Is.True);offset.X.TryToDouble(out double x);offset.Y.TryToDouble(out double y);offset.Z.TryToDouble(out double z);
                for(int vertex=0;vertex<side*side;vertex++){
                    var actual=soup.Vertices[cell*side*side+vertex];var expected=vertices[vertex].Position;
                    Assert.That(BitConverter.DoubleToInt64Bits(actual.X),Is.EqualTo(BitConverter.DoubleToInt64Bits(x+expected.x)));
                    Assert.That(BitConverter.DoubleToInt64Bits(actual.Y),Is.EqualTo(BitConverter.DoubleToInt64Bits(y+expected.y)));
                    Assert.That(BitConverter.DoubleToInt64Bits(actual.Z),Is.EqualTo(BitConverter.DoubleToInt64Bits(z+expected.z)));
                }
            }
        }
        private static IEnumerator Run(int n,bool packed=false){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("Native compute/readback unavailable; streamed terrain GPU unverified.");}
            using(var rig=new StreamedGpuHeightInputTests.Rig()){
                var frame=n==8?StreamedGpuHeightInputTests.Frame(4,26,(1UL<<26)/3,(1UL<<26)/2+11):StreamedGpuHeightInputTests.Frame(4,5,11,20);
                // GPU入力が参照する主tileを先に揃え、CellのLogical原点も同じ実データから高さを持ち上げる。
                rig.Prepare(in frame,n);var key=frame.Key;var go=new GameObject("Streamed GPU terrain native test");go.SetActive(false);
                try{
                    var terrain=go.AddComponent<PlanetHeightTerrainSource>();
                    typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(terrain,128);
                    typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(terrain,0);
                    terrain.GridQuads=n;terrain.HeightShiftThreshold=0;terrain.GenerationBudget=1;terrain.BuildMillisecondsPerFrame=1000;
                    terrain.Configure(new PlanetAmplifiedHeightProvider(rig.Provider,1737400,1,.05,.8,.001,123),1737400,30,4);terrain.CellHeights=rig.Source;
                    terrain.GpuGenerationShader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/Gpu/PlanetGpuGeneration.compute");Assert.That(terrain.GpuGenerationShader,Is.Not.Null);
                    if(packed){terrain.IndexedTerrain=true;terrain.ExactTerrainSlots=64;terrain.PackedTerrain=true;}go.SetActive(true);terrain.Request(in key,1);yield return Await(terrain,rig,()=>terrain.IsReady(in key));
                    Assert.That(terrain.GpuBuiltCells,Is.EqualTo(1));Assert.That(terrain.GpuFallbackInputs,Is.Zero);CompareCpu(terrain,in key);
                    Assert.That(terrain.TryReadbackCellForDiagnostics(in key,out _,out var built),Is.True);var point=built.Origin;
                    terrain.SetContactRegions(new[]{new PlanetContactRegion(in point,.001f,key.Level)});Assert.That(terrain.ContactRegionsReady,Is.False);
                    var soup=new PlanetTriangleSoup();Assert.That(terrain.TryBuildContactTerrain(in point,.001f,key.Level,soup),Is.True);
                    int submitted=terrain.GpuSubmittedCells;yield return Await(terrain,rig,()=>terrain.ContactRegionsReady);Assert.That(terrain.GpuSubmittedCells,Is.EqualTo(submitted));CompareContact(terrain,in point,key.Level,soup);
                }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
            }
        }
        [UnityTest] public IEnumerator PackedEightQuadStreamedTerrainUsesGpuAndThenExactCpuContact(){yield return Run(8,true);}
        [UnityTest] public IEnumerator PackedSixteenQuadStreamedTerrainUsesGpuAndThenExactCpuContact(){yield return Run(16,true);}
        [UnityTest] public IEnumerator EightQuadStreamedTerrainUsesGpuAndThenExactCpuContact(){yield return Run(8);}
        [UnityTest] public IEnumerator SixteenQuadStreamedTerrainUsesGpuAndThenExactCpuContact(){yield return Run(16);}
    }
}
