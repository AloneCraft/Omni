using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.PlanetSurface.Tests{
    /// <summary>GPU残差高さをCPU正本と比較します。同期GPU読み戻しは使用しません。</summary>
    public sealed class SurfaceDetailGpuTests{
        [UnityTest]
        public IEnumerator GeneratedResidual_AgreesWithCpuWithoutDoubleCounting(){
            Assert.That(SystemInfo.supportsComputeShaders,Is.True,"対象のGPU検証環境が必要です。");
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface/SurfaceDetail.compute");
            Assert.That(shader,Is.Not.Null);
            const int resolution=16,size=resolution+2;
            const double radius=1737400,meshSpacing=2,tileSpacing=0.1;
            var source=new ConstrainedSurfaceEvaluator(new float[32*16],32,16,radius,new SurfaceGenerationSettings());
            var points=new SurfaceDetailPoint[size*size*source.BandCount];
            var expected=new double[size*size];
            for(int y=0;y<size;y++){
                for(int x=0;x<size;x++){
                    SurfaceVector p=new SurfaceVector(301.17+(x-1)*tileSpacing,radius,721.32+(y-1)*tileSpacing);
                    expected[y*size+x]=source.SampleHeightMeters(p,0)-source.SampleHeightMeters(p,meshSpacing);
                    for(int band=0;band<source.BandCount;band++){
                        points[(y*size+x)*source.BandCount+band]=source.PrepareDetailPoint(p,band,meshSpacing);
                    }
                }
            }
            var generator=new SurfaceDetailTileGenerator(shader);
            using(var tile=generator.Generate(points,resolution,source.BandCount,tileSpacing,16*1024*1024)){
                AsyncGPUReadbackRequest request=AsyncGPUReadback.Request(tile.Height,0,TextureFormat.RFloat);
                double deadline=UnityEditor.EditorApplication.timeSinceStartup+30;
                while(!request.done&&UnityEditor.EditorApplication.timeSinceStartup<deadline){
                    // EditModeではGame Viewが停止中でも非同期キューを進めます。同期待機は行いません。
                    EditorApplication.QueuePlayerLoopUpdate();
                    SceneView.RepaintAll();
                    request.Update();
                    yield return null;
                }
                Assert.That(request.done,Is.True,"GPU読み戻しがタイムアウトしました。");
                Assert.That(request.hasError,Is.False);
                var actual=request.GetData<float>();
                double maximum=0;
                for(int i=0;i<expected.Length;i++){maximum=Math.Max(maximum,Math.Abs(actual[i]-expected[i]));}
                TestContext.WriteLine($"CPU/GPU residual max error={maximum:R} m, graphics API={SystemInfo.graphicsDeviceType}");
                Assert.That(maximum,Is.LessThan(0.001));
                request=AsyncGPUReadback.Request(tile.NormalRoughness,0);
                deadline=UnityEditor.EditorApplication.timeSinceStartup+30;
                while(!request.done&&UnityEditor.EditorApplication.timeSinceStartup<deadline){
                    EditorApplication.QueuePlayerLoopUpdate();
                    SceneView.RepaintAll();
                    request.Update();
                    yield return null;
                }
                Assert.That(request.done&&!request.hasError,Is.True);
                var normals=request.GetData<Color>();
                foreach(Color value in normals){
                    Assert.That(float.IsFinite(value.r)&&float.IsFinite(value.g)&&float.IsFinite(value.b),Is.True);
                    Assert.That(value.a,Is.InRange(0.65f,0.98f));
                }
            }
        }
    }
}
