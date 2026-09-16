using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.PlanetSurface.Tests{
    /// <summary>月面材質でメッシュ法線を置き換える最終法線を、独立したCPU球面差分と比較します。</summary>
    public sealed class SurfaceFullNormalGpuTests{
        [Test]
        public void FullNormalInput_DoesNotDependOnMeshLod(){
            const double radius=1737400;
            var source=Source(radius);
            var key=new SurfaceTileKey(0,18,131000,131000);
            var fine=new SurfaceDetailPatchRequest(source,key,radius,64,0.25,true);
            var coarse=new SurfaceDetailPatchRequest(source,key,radius,64,2,true);
            while(fine.Step()){}
            while(coarse.Step()){}
            Assert.That(fine.FullSurfaceNormals,Is.True);
            Assert.That(Math.Abs(fine.ReferenceHeightMeters),Is.GreaterThan(100));
            Assert.That(fine.Corrections,Is.EqualTo(coarse.Corrections));
            for(int i=0;i<fine.Bands.Length;i++){
                Assert.That(fine.Bands[i].Parameters,Is.EqualTo(coarse.Bands[i].Parameters));
            }
        }

        [UnityTest]
        public IEnumerator FullNormal_MatchesCpuHeightAndPlanetSpaceGradient(){
            const double radius=1737400;
            var source=Source(radius);
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface/SurfaceDetail.compute");
            var generator=new SurfaceDetailTileGenerator(shader);
            double maximumHeight=0,maximumNormal=0;
            foreach(var key in new[]{new SurfaceTileKey(0,18,131000,131000),
                // MoonSurfaceVerificationの着陸方向（longitude=-0.3, latitude=0.1）です。
                // 実Playerで生成済みパッチだけ最終法線がゼロになる回帰を、同じ領域で検出します。
                new SurfaceTileKey(0,18,90526,144837),
                new SurfaceTileKey(2,18,262143,262143),new SurfaceTileKey(4,18,131072,131072)}){
                var input=new SurfaceDetailPatchRequest(source,key,radius,64,0.5,true);
                while(input.Step()){}
                using(var tile=generator.Generate(input,4*1024*1024)){
                    Assert.That(tile.NormalsInPlanetSpace,Is.True);
                    var readback=AsyncGPUReadback.Request(tile.Height,0,TextureFormat.RFloat);
                    double deadline=EditorApplication.timeSinceStartup+30;
                    while(!readback.done&&EditorApplication.timeSinceStartup<deadline){
                        EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();readback.Update();yield return null;
                    }
                    Assert.That(readback.done&&!readback.hasError,Is.True);
                    var heights=readback.GetData<float>();
                    var positions=new SurfaceVector[68*68];
                    for(int y=0;y<68;y++){
                        for(int x=0;x<68;x++){
                            var direction=input.PixelDirection(x,y);
                            double expected=source.SampleHeightMeters(direction,input.NormalSpacingMeters);
                            maximumHeight=Math.Max(maximumHeight,Math.Abs(heights[y*68+x]+input.ReferenceHeightMeters-expected));
                            positions[y*68+x]=direction*(radius+expected);
                        }
                    }
                    readback=AsyncGPUReadback.Request(tile.NormalRoughness,0,TextureFormat.RGBAFloat);
                    deadline=EditorApplication.timeSinceStartup+30;
                    while(!readback.done&&EditorApplication.timeSinceStartup<deadline){
                        EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();readback.Update();yield return null;
                    }
                    Assert.That(readback.done&&!readback.hasError,Is.True);
                    var normals=readback.GetData<Color>();
                    for(int y=0;y<66;y++){
                        for(int x=0;x<66;x++){
                            int p=(y+1)*68+x+1;
                            var expected=SurfaceVector.Cross(positions[p+1]-positions[p-1],positions[p+68]-positions[p-68]).Normalized;
                            var radial=positions[p].Normalized;
                            if(expected.X*radial.X+expected.Y*radial.Y+expected.Z*radial.Z<0){expected=expected*(-1);}
                            var value=normals[y*66+x];
                            var actual=new SurfaceVector(value.r*2-1,value.g*2-1,value.b*2-1);
                            maximumNormal=Math.Max(maximumNormal,(expected-actual).Length);
                        }
                    }
                }
            }
            TestContext.WriteLine($"Full surface GPU: height error={maximumHeight:R} m, normal vector error={maximumNormal:R}");
            Assert.That(maximumHeight,Is.LessThan(0.001));
            Assert.That(maximumNormal,Is.LessThan(0.003));
        }

        [UnityTest]
        public IEnumerator FullNormal_SharedCubeEdgeHasSameLightingNormal(){
            const double radius=1737400;
            var source=Source(radius);
            var generator=new SurfaceDetailTileGenerator(AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface/SurfaceDetail.compute"));
            Color[] first=null;
            double maximum=0;
            // face 0/2 は東辺同士で接続し、Vの向きは同じです。
            foreach(int face in new[]{0,2}){
                var key=new SurfaceTileKey(face,18,262143,131000);
                double meshSpacing=0.25;
                if(face==2){meshSpacing=2;}
                var input=new SurfaceDetailPatchRequest(source,key,radius,64,meshSpacing,true);
                while(input.Step()){}
                using(var tile=generator.Generate(input,4*1024*1024)){
                    var readback=AsyncGPUReadback.Request(tile.NormalRoughness,0,TextureFormat.RGBAFloat);
                    double deadline=EditorApplication.timeSinceStartup+30;
                    while(!readback.done&&EditorApplication.timeSinceStartup<deadline){
                        EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();readback.Update();yield return null;
                    }
                    Assert.That(readback.done&&!readback.hasError,Is.True);
                    var data=readback.GetData<Color>().ToArray();
                    if(first==null){first=data;continue;}
                    for(int y=1;y<=64;y++){
                        // haloと最終core画素の線形補間が、ちょうど共通辺の値になります。
                        Color a=(first[y*66+64]+first[y*66+65])*0.5f;
                        Color b=(data[y*66+64]+data[y*66+65])*0.5f;
                        var na=new Vector3(a.r*2-1,a.g*2-1,a.b*2-1).normalized;
                        var nb=new Vector3(b.r*2-1,b.g*2-1,b.b*2-1).normalized;
                        maximum=Math.Max(maximum,(na-nb).magnitude);
                    }
                }
            }
            TestContext.WriteLine($"Full normal shared Cube edge error={maximum:R}");
            Assert.That(maximum,Is.LessThan(0.003));
        }

        private static ConstrainedSurfaceEvaluator Source(double radius){
            // 定数でない基準地形を含め、追加地形だけの法線で誤って合格しないようにします。
            var basis=new SphericalHeightGrid(5760,2880,(x,y)=>1200+700*Math.Sin(x*400*2*Math.PI/5760)*
                Math.Sin((y+0.5)*Math.PI/2880)+400*Math.Cos((y+0.5)*Math.PI/2880),2300);
            return new ConstrainedSurfaceEvaluator(basis,radius,new SurfaceGenerationSettings());
        }
    }
}
