using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.PlanetSurface.Tests{
    /// <summary>施設内・外周・自然地形のGPU高さと最終法線を、合成後のCPU地形と比較します。</summary>
    public sealed class SurfaceHeightLayerGpuTests{
        [UnityTest]
        public IEnumerator LayeredGpu_MatchesCpuAcrossFacilityAndRegionalFeathers()=>ValidateLayers(false);

        [UnityTest]
        public IEnumerator BaseLayeredGpu_PreservesDetailAcrossFacilityAndRegionalFeathers()=>ValidateLayers(true);

        /// <summary>従来の全標高合成と低周波のみの置換を、同じ8領域で実GPU出力と比較します。</summary>
        private static IEnumerator ValidateLayers(bool preserveDetail){
            const double radius=1737400;
            var natural=SurfaceHeightLayerTests.Natural();
            var regional=(ISurfaceHeightOverride)SurfaceHeightLayerTests.Override((x,z)=>-700+x*0.01+z*0.02,"gpu-region");
            var facility=(ISurfaceHeightOverride)SurfaceHeightLayerTests.Override((x,z)=>-718.5,"gpu-facility",55,45,20,true);
            IProceduralSurfaceHeightSource source=new LayeredSurfaceHeightSource(natural,regional,facility);
            if(preserveDetail){source=SurfaceHeightLayerTests.ComposeBase(natural,new[]{regional},new[]{facility});}
            var generator=new SurfaceDetailTileGenerator(AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface/SurfaceDetail.compute"));
            double maxHeight=0,maxNormal=0;
            // 1区画は約13m。中心・施設の20m幅外周・局所実測の64m幅外周・自然地形を検証します。
            foreach(int columnOffset in new[]{0,2,3,4,14,17,19,23}){
                var key=new SurfaceTileKey(0,18,131072+columnOffset,131072);
                var input=new SurfaceDetailPatchRequest(source,key,radius,32,0.5,true);
                while(input.Step()){}
                Assert.That(input.InputBytes,Is.EqualTo(36*36*8+source.NaturalSource.BandCount*48));
                using(var tile=generator.Generate(input,4*1024*1024)){
                    var readback=AsyncGPUReadback.Request(tile.Height,0,TextureFormat.RFloat);
                    double deadline=EditorApplication.timeSinceStartup+30;
                    while(!readback.done&&EditorApplication.timeSinceStartup<deadline){
                        EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();readback.Update();yield return null;
                    }
                    Assert.That(readback.done&&!readback.hasError,Is.True);
                    var heights=readback.GetData<float>();var positions=new SurfaceVector[36*36];
                    for(int y=0;y<36;y++){
                        for(int x=0;x<36;x++){
                            var direction=input.PixelDirection(x,y);
                            double height=source.SampleHeightMeters(direction,input.NormalSpacingMeters);
                            maxHeight=Math.Max(maxHeight,Math.Abs(heights[y*36+x]+input.ReferenceHeightMeters-height));
                            positions[y*36+x]=direction*(radius+height);
                        }
                    }
                    readback=AsyncGPUReadback.Request(tile.NormalRoughness,0,TextureFormat.RGBAFloat);
                    deadline=EditorApplication.timeSinceStartup+30;
                    while(!readback.done&&EditorApplication.timeSinceStartup<deadline){
                        EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();readback.Update();yield return null;
                    }
                    Assert.That(readback.done&&!readback.hasError,Is.True);
                    var normals=readback.GetData<Color>();
                    for(int y=0;y<34;y++){
                        for(int x=0;x<34;x++){
                            int p=(y+1)*36+x+1;
                            var expected=SurfaceVector.Cross(positions[p+1]-positions[p-1],positions[p+36]-positions[p-36]).Normalized;
                            var radial=positions[p].Normalized;
                            if(expected.X*radial.X+expected.Y*radial.Y+expected.Z*radial.Z<0){expected=expected*(-1);}
                            Color value=normals[y*34+x];
                            maxNormal=Math.Max(maxNormal,(expected-new SurfaceVector(value.r*2-1,value.g*2-1,value.b*2-1)).Length);
                        }
                    }
                }
            }
            TestContext.WriteLine(SurfaceVerificationLog.Format($"Layered GPU: preserveDetail={preserveDetail}; maxHeight={maxHeight:R} m, maxNormal={maxNormal:R}",DateTimeOffset.UtcNow));
            Assert.That(maxHeight,Is.LessThan(0.001));Assert.That(maxNormal,Is.LessThan(0.003));
        }

        [Test]
        public void InvalidFramesAndDirections_AreRejectedBeforeSampling(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>new LocalSurfaceHeightOverride(1000,default,
                new SurfaceVector(1,0,0),20,20,5,(x,z)=>0,1,"invalid",false));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new LocalSurfaceHeightOverride(1000,new SurfaceVector(0,1,0),
                new SurfaceVector(0,1,0),20,20,5,(x,z)=>0,1,"invalid",false));
            var source=new LayeredSurfaceHeightSource(SurfaceHeightLayerTests.Natural());
            Assert.Throws<ArgumentOutOfRangeException>(()=>source.SampleHeightBlend(default));
        }

        [Test]
        public void LocalFrame_WorksOnDifferentRadiusAndAcrossLongitudeWrap(){
            const double radius=1000000;
            var source=new LayeredSurfaceHeightSource(SurfaceHeightLayerTests.Natural(radius),
                new LocalSurfaceHeightOverride(radius,new SurfaceVector(0,-1,0),new SurfaceVector(-1,0,0),
                    55,45,20,(x,z)=>-12.5,100,"other-body-pad",true));
            foreach(double x in new[]{-30.0,0,30}){
                var direction=new SurfaceVector(-Math.Sin(x/radius),-Math.Cos(x/radius),0);
                Assert.That(source.SampleHeightMeters(direction,0.5),Is.EqualTo(-12.5));
                Assert.That(source.SampleHeightBlend(direction).ScatterWeight,Is.EqualTo(0));
            }
            Assert.That(source.SampleHeightBlend(new SurfaceVector(0,1,0)).ScatterWeight,Is.EqualTo(1));
        }
    }
}
