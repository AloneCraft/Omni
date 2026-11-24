using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>通常のHeightTerrainSourceからGPU生成し、CPUの実builder・移動した接地・pool作り直しと比較する。</summary>
    public sealed class PlanetGpuHeightTerrainSourceTests{
        private static PlanetHeightTerrainSource Create(GameObject go,int n,IPlanetHeightProvider provider,float radius=1737400,bool packed=false){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback){Assert.Ignore("GPU asynchronous generation unavailable; terrain integration unverified.");}
            go.SetActive(false);var source=go.AddComponent<PlanetHeightTerrainSource>();
            typeof(VirtualGeometryClusterSource).GetField("poolCapacity",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,256);
            typeof(PlanetHeightTerrainSource).GetField("workerCount",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,0);
            source.GridQuads=n;source.HeightShiftThreshold=0;source.BuildMillisecondsPerFrame=1000;source.GenerationBudget=64;
            source.Configure(provider,radius,30,4);source.GpuGenerationShader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/World/Gpu/PlanetGpuGeneration.compute");
            Assert.That(source.GpuGenerationShader,Is.Not.Null);if(packed){source.IndexedTerrain=true;source.ExactTerrainSlots=128;source.PackedTerrain=true;}go.SetActive(true);return source;
        }
        private static void Pump(PlanetHeightTerrainSource source){
            // EditModeのyieldはrender frameを進めない。これは制御した生成ステップで、frame時間の測定には使わない。
            typeof(VirtualGeometryClusterSource).GetField("lastGenerationFrame",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,-1);
            typeof(PlanetLayerSource).GetMethod("TouchPinned",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);
            typeof(PlanetLayerSource).GetMethod("FlushRequests",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,null);
            typeof(VirtualGeometryClusterSource).GetMethod("OnBeginContextRendering",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(source,new object[]{default(ScriptableRenderContext),new List<Camera>()});
        }
        private static IEnumerator Await(PlanetHeightTerrainSource source,Func<bool> ready){
            double deadline=EditorApplication.timeSinceStartup+15;
            while(!ready()&&EditorApplication.timeSinceStartup<deadline){Pump(source);yield return null;}
            Assert.That(ready(),Is.True,"GPU terrain did not complete within 15 seconds: "+source.LastGpuGenerationFailure);
            Assert.That(source.LastError,Is.Null);Assert.That(source.LastGpuGenerationFailure,Is.Null);Assert.That(source.GpuFailedCells,Is.Zero);
        }
        private static PlanetCellKey Key(int face,int level=26)=>new PlanetCellKey(face,level,new PlanetCellCoordinate((1UL<<level)/3,0),new PlanetCellCoordinate((1UL<<level)/2,0));
        private static IPlanetHeightProvider Provider(bool pixel){var layer=new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,1737400,1,.05,.8,.001,123);return pixel?PlanetNoiseShadingSource.Create(layer,32):layer;}
        private static IEnumerator CheckGeometry(int n,bool packed=false){
            foreach(bool pixel in new[]{false,true}){
                var go=new GameObject("GPU terrain input parity");var provider=Provider(pixel);
                try{
                    var source=Create(go,n,provider,packed:packed);var keys=new List<PlanetCellKey>();for(int face=0;face<6;face++){var key=Key(face);keys.Add(key);source.Request(in key,1);}
                    yield return Await(source,()=>keys.TrueForAll(key=>source.IsReady(in key)));
                    Assert.That(source.GpuBuiltCells,Is.EqualTo(6));Assert.That(source.GpuSubmittedCells,Is.EqualTo(6));Assert.That(source.GpuFallbackInputs,Is.Zero);
                    Assert.That(source.BuiltCells,Is.EqualTo(6),"Only the six permanent roots should use CPU generation");
                    if(packed){Assert.That(source.PoolVertices.count,Is.EqualTo(1));Assert.That(source.TerrainExactSlotsUsed,Is.EqualTo(6));}
                    double maximumPositionQuads=0;float maximumNormalDegrees=0;
                    foreach(var key in keys){
                        Assert.That(source.TryReadbackCellForDiagnostics(in key,out var actual,out var frame),Is.True);
                        var expected=new VirtualGeometryPackedVertex[(n+1)*(n+5)];var builder=new PlanetCellMeshBuilder(n);
                        float spacing=source.Selector.QuadArc(key.Level);PlanetCellSelector.FaceRange(in key,out float s,out float t,out float size);
                        Assert.That(builder.Build(in frame,source.Radius,provider,spacing,source.Selector.SkirtDepth(key.Level),new Vector4(s,t,size,0),expected,0,out _,out _,out _),Is.True);
                        for(int i=0;i<actual.Length;i++){
                            maximumPositionQuads=Math.Max(maximumPositionQuads,Vector3.Distance(actual[i].Position,expected[i].Position)/spacing);
                            maximumNormalDegrees=Math.Max(maximumNormalDegrees,Vector3.Angle(actual[i].Normal,expected[i].Normal));
                            Assert.That(actual[i].UV,Is.EqualTo(expected[i].UV));
                        }
                    }
                    TestContext.WriteLine("GPU terrain n="+n+" pixelShading="+pixel+" maximumPositionQuads="+maximumPositionQuads+" maximumNormalDegrees="+maximumNormalDegrees);
                    Assert.That(maximumPositionQuads,Is.LessThan(.001));Assert.That(maximumNormalDegrees,Is.LessThan(.1));
                }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
            }
        }
        [UnityTest] public IEnumerator PackedEightQuadTerrainMatchesTheCpuProvider(){yield return CheckGeometry(8,true);}
        [UnityTest] public IEnumerator PackedSixteenQuadTerrainMatchesTheCpuProvider(){yield return CheckGeometry(16,true);}
        [UnityTest] public IEnumerator EightQuadTerrainMatchesTheCpuProvider(){yield return CheckGeometry(8);}
        [UnityTest] public IEnumerator SixteenQuadTerrainMatchesTheCpuProvider(){yield return CheckGeometry(16);}
        [UnityTest]
        public IEnumerator ContactMovesOntoGpuGeometryAndThenUsesIdenticalCpuVertices(){yield return CheckContact(false);}
        [UnityTest] public IEnumerator PackedContactMovesOntoGpuGeometryAndThenUsesIdenticalCpuVertices(){yield return CheckContact(true);}
        private static IEnumerator CheckContact(bool packed){
            var go=new GameObject("GPU terrain CPU contact promotion");
            try{
                var source=Create(go,8,Provider(false),packed:packed);var key=Key(4);source.Request(in key,1);yield return Await(source,()=>source.IsReady(in key));
                Assert.That(source.TryReadbackCellForDiagnostics(in key,out _,out var center),Is.True);var point=center.Origin;
                source.SetContactRegions(new[]{new PlanetContactRegion(in point,.001f,key.Level)});Assert.That(source.ContactRegionsReady,Is.False);Assert.That(source.IsReady(in key),Is.False);
                var soup=new PlanetTriangleSoup();Assert.That(source.TryBuildContactTerrain(in point,.001f,key.Level,soup),Is.True);
                int submitted=source.GpuSubmittedCells;yield return Await(source,()=>source.ContactRegionsReady);Assert.That(source.GpuSubmittedCells,Is.EqualTo(submitted));
                var covered=new List<PlanetCellKey>(PlanetCellLocator.KeysAround(in point,.001f,key.Level,source.Radius));int side=9;
                Assert.That(soup.Vertices.Count,Is.EqualTo(covered.Count*side*side));
                for(int cell=0;cell<covered.Count;cell++){
                    var current=covered[cell];Assert.That(source.TryReadbackCellForDiagnostics(in current,out var vertices,out var frame),Is.True);
                    Assert.That(global::Omni.Logical.Vector3.TrySubtract(frame.Origin,in point,out var offset),Is.True);offset.X.TryToDouble(out double x);offset.Y.TryToDouble(out double y);offset.Z.TryToDouble(out double z);
                    for(int vertex=0;vertex<side*side;vertex++){
                        var actual=soup.Vertices[cell*side*side+vertex];var expected=vertices[vertex].Position;
                        Assert.That(BitConverter.DoubleToInt64Bits(actual.X),Is.EqualTo(BitConverter.DoubleToInt64Bits(x+expected.x)));
                        Assert.That(BitConverter.DoubleToInt64Bits(actual.Y),Is.EqualTo(BitConverter.DoubleToInt64Bits(y+expected.y)));
                        Assert.That(BitConverter.DoubleToInt64Bits(actual.Z),Is.EqualTo(BitConverter.DoubleToInt64Bits(z+expected.z)));
                    }
                }
            }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        }
        [UnityTest]
        public IEnumerator RebuildingDuringATerrainDispatchDoesNotPublishTheOldCells(){yield return CheckRebuild(false);}
        [UnityTest] public IEnumerator RebuildingDuringAPackedDispatchDoesNotPublishTheOldCells(){yield return CheckRebuild(true);}
        private static IEnumerator CheckRebuild(bool packed){
            var go=new GameObject("GPU terrain rebuild in flight");
            try{
                var source=Create(go,8,Provider(false),packed:packed);var key=Key(4);source.Request(in key,1);Pump(source);Assert.That(source.GpuSubmittedCells,Is.EqualTo(1));Assert.That(source.IsReady(in key),Is.False);
                source.GridQuads=16;double deadline=EditorApplication.timeSinceStartup+15;
                while(PlanetGpuGenerationDispatch.ActiveBatches!=0&&EditorApplication.timeSinceStartup<deadline){yield return null;}
                Assert.That(PlanetGpuGenerationDispatch.ActiveBatches,Is.Zero);Assert.That(source.IsReady(in key),Is.False);Assert.That(source.GpuBuiltCells,Is.Zero);Assert.That(source.LastGpuGenerationFailure,Is.Null);
            }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        }
        private sealed class ConstantCpuHeight:IPlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>1;
            public double SampleHeightMeters(double x,double y,double z,double spacing)=>1;
        }
        [UnityTest]
        public IEnumerator UnsupportedHeightUsesCpuAndReportsTheMissingContract(){
            var go=new GameObject("GPU unsupported height contract");
            try{
                var source=Create(go,8,new ConstantCpuHeight());var key=Key(4);source.Request(in key,1);yield return Await(source,()=>source.IsReady(in key));
                Assert.That(source.GpuSubmittedCells,Is.Zero);Assert.That(source.GpuFallbackInputs,Is.EqualTo(1));Assert.That(source.BuiltCells,Is.EqualTo(7));Assert.That(source.GpuGenerationReason,Does.Contain("ConstantCpuHeight"));
            }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        }
        private sealed class WaitingHeight:IPlanetGpuHeightInputSource{
            public bool Available;
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double x,double y,double z,double spacing)=>0;
            public PlanetGpuHeightInputStatus PrepareGpuHeightInput(in PlanetCellFrame frame,int gridQuads,double spacing,int maximumPatches,out PlanetGpuHeightBasis input,out string reason){input=Available?new PlanetGpuHeightBasis(0,0):null;reason=Available?null:"waiting for immutable input";return Available?PlanetGpuHeightInputStatus.Ready:PlanetGpuHeightInputStatus.Pending;}
        }
        [UnityTest]
        public IEnumerator PendingGpuInputKeepsTheParentAndDoesNotGenerateAPlaceholder(){
            var go=new GameObject("GPU input pending");var height=new WaitingHeight();
            try{
                var source=Create(go,8,height);var key=Key(4);source.Request(in key,1);Pump(source);
                Assert.That(source.GpuSubmittedCells,Is.Zero);Assert.That(source.GpuFallbackInputs,Is.Zero);Assert.That(source.BuiltCells,Is.EqualTo(6));Assert.That(source.GpuPendingInputs,Is.GreaterThan(0));Assert.That(source.IsReady(in key),Is.False);
                var parent=PlanetCellKey.Root(4);Assert.That(source.IsReady(in parent),Is.True);
                height.Available=true;yield return null;yield return Await(source,()=>source.IsReady(in key));Assert.That(source.GpuBuiltCells,Is.EqualTo(1));Assert.That(source.BuiltCells,Is.EqualTo(6));
            }finally{AsyncGPUReadback.WaitAllRequests();UnityEngine.Object.DestroyImmediate(go);}
        }
    }
}
