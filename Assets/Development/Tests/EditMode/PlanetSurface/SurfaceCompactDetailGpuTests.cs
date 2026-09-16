using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.PlanetSurface.Tests{
    /// <summary>コンパクト入力を実D3D12/WebGPUで正本と比較する、近傍高さ・法線の検証です。</summary>
    public sealed class SurfaceCompactDetailGpuTests{
        [UnityTest]
        public IEnumerator CompactHeight_AtRuntimeResolutionMatchesCpuTruthWithinOneMillimetre(){
            const double radius=1737400;
            const int resolution=256;
            // 非定数の低周波地形を含め、縮小補正格子が追加地形だけで偶然一致しないようにします。
            var grid=new SphericalHeightGrid(5760,2880,(x,y)=>1200+700*Math.Sin(x*400*2*Math.PI/5760)*
                Math.Sin((y+0.5)*Math.PI/2880)+400*Math.Cos((y+0.5)*Math.PI/2880),2300);
            var source=new ConstrainedSurfaceEvaluator(grid,radius,new SurfaceGenerationSettings());
            var input=new SurfaceDetailPatchRequest(source,new SurfaceTileKey(0,18,131072,131072),
                radius,resolution,0.25,true);
            Assert.That(input.CorrectionSize,Is.EqualTo(68));
            while(input.Step()){}
            var generator=new SurfaceDetailTileGenerator(AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface/SurfaceDetail.compute"));
            using(var tile=generator.Generate(input,8*1024*1024)){
                var readback=AsyncGPUReadback.Request(tile.Height,0,TextureFormat.RFloat);
                double deadline=EditorApplication.timeSinceStartup+30;
                while(!readback.done&&EditorApplication.timeSinceStartup<deadline){
                    EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();readback.Update();yield return null;
                }
                Assert.That(readback.done&&!readback.hasError,Is.True);
                var heights=readback.GetData<float>();
                double maximum=0;
                for(int y=0;y<input.HeightSize;y++){
                    for(int x=0;x<input.HeightSize;x++){
                        SurfaceVector direction=input.PixelDirection(x,y);
                        double expected=source.SampleHeightMeters(direction,input.NormalSpacingMeters);
                        maximum=Math.Max(maximum,
                            Math.Abs(heights[y*input.HeightSize+x]+input.ReferenceHeightMeters-expected));
                    }
                }
                TestContext.WriteLine(SurfaceVerificationLog.Format(
                    $"Compact 256 GPU height max error={maximum:R} m; correction={input.CorrectionSize}²; "+
                    $"API={SystemInfo.graphicsDeviceType}",DateTimeOffset.UtcNow));
                Assert.That(maximum,Is.LessThan(0.001));
            }
        }

        [UnityTest]
        public IEnumerator CompactHeight_MatchesCpuAtPolesWrapAndCubeFaces(){
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface/SurfaceDetail.compute");
            Assert.That(shader,Is.Not.Null);
            const double radius=1737400;
            // 基準値は相殺されるため0とし、補正には実NASA全球と同じサンプル配置を使用します。
            var grid=new SphericalHeightGrid(5760,2880,(x,y)=>0,0);
            var source=new ConstrainedSurfaceEvaluator(grid,radius,new SurfaceGenerationSettings());
            var generator=new SurfaceDetailTileGenerator(shader);
            var keys=new[]{
                new SurfaceTileKey(0,16,32768,32768),new SurfaceTileKey(0,16,65535,32768),
                new SurfaceTileKey(2,16,65535,32768),new SurfaceTileKey(4,16,32768,32768),
                new SurfaceTileKey(5,16,32768,32768),new SurfaceTileKey(1,20,524288,524288),
                new SurfaceTileKey(0,16,65535,65535),new SurfaceTileKey(2,16,65535,65535)
            };
            double maximum=0,energy=0;
            foreach(var key in keys){
                double meshSpacing=2*radius/(1<<key.Level)/16;
                var input=new SurfaceDetailPatchRequest(source,key,radius,64,meshSpacing);
                Assert.Throws<InvalidOperationException>(()=>generator.Generate(input,4*1024*1024));
                while(input.Step()){}
                Assert.Throws<InvalidOperationException>(()=>generator.Generate(input,1));
                using(var tile=generator.Generate(input,4*1024*1024)){
                    Assert.That(tile.Height.width,Is.EqualTo(68));
                    Assert.That(tile.NormalRoughness.width,Is.EqualTo(66));
                    Assert.That(tile.CoreResolution,Is.EqualTo(64));Assert.That(tile.NormalHaloPixels,Is.EqualTo(1));
                    Assert.That(tile.GpuBytes,Is.EqualTo(68*68*4L+66*66*8L));
                    var request=AsyncGPUReadback.Request(tile.Height,0,TextureFormat.RFloat);
                    double deadline=EditorApplication.timeSinceStartup+30;
                    while(!request.done&&EditorApplication.timeSinceStartup<deadline){
                        EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();request.Update();yield return null;
                    }
                    Assert.That(request.done&&!request.hasError,Is.True,$"高さ読み戻し: {key}");
                    float[] heights=request.GetData<float>().ToArray();
                    for(int y=0;y<input.HeightSize;y++){
                        for(int x=0;x<input.HeightSize;x++){
                            SurfaceVector direction=input.PixelDirection(x,y);
                            double expected=source.SampleHeightMeters(direction,input.NormalSpacingMeters)-
                                source.SampleHeightMeters(direction,input.MeshSpacingMeters);
                            double actual=heights[y*input.HeightSize+x];
                            maximum=Math.Max(maximum,Math.Abs(actual-expected));energy=Math.Max(energy,Math.Abs(expected));
                            Assert.That(actual,Is.EqualTo(expected).Within(0.001),$"{key}, ({x},{y})");
                        }
                    }
                    request=AsyncGPUReadback.Request(tile.NormalRoughness,0,TextureFormat.RGBAFloat);
                    deadline=EditorApplication.timeSinceStartup+30;
                    while(!request.done&&EditorApplication.timeSinceStartup<deadline){
                        EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();request.Update();yield return null;
                    }
                    Assert.That(request.done&&!request.hasError,Is.True,$"法線読み戻し: {key}");
                    var normals=request.GetData<Color>();
                    for(int y=0;y<66;y++){
                        for(int x=0;x<66;x++){
                            int p=(y+1)*68+x+1;
                            float hu=(heights[p+1]-heights[p-1])*32,hv=(heights[p+68]-heights[p-68])*32;
                            float u=(x-0.5f)/64-0.5f,v=(y-0.5f)/64-0.5f;
                            Vector3 du=input.Frame.Du+input.Frame.Duu*(2*u)+input.Frame.Duv*v;
                            Vector3 dv=input.Frame.Dv+input.Frame.Duv*u+input.Frame.Dvv*(2*v);
                            float projected=Vector3.Dot(dv,du.normalized);
                            float dx=hu/du.magnitude,dy=(hv-projected*dx)/(dv-du.normalized*projected).magnitude;
                            Vector3 expected=new Vector3(-dx,-dy,1).normalized;
                            Color encoded=normals[y*66+x];
                            Vector3 actual=new(encoded.r*2-1,encoded.g*2-1,encoded.b*2-1);
                            Assert.That((actual-expected).magnitude,Is.LessThan(0.002),$"実寸法線: {key}, ({x},{y})");
                            Assert.That(encoded.a,Is.InRange(0.649f,0.981f));
                        }
                    }
                }
            }
            Assert.That(energy,Is.GreaterThan(0.001),"帯域を消して一致させないこと。");
            TestContext.WriteLine($"Compact CPU/GPU height max error={maximum:R} m, residual peak={energy:R} m, API={SystemInfo.graphicsDeviceType}");
        }
    }
}
