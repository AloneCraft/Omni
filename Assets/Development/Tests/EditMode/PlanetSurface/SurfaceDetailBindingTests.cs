using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>生成待ち、非表示、再表示で古いatlas layerを描画しない月面接続の検証です。</summary>
    public sealed class SurfaceDetailBindingTests{
        [Test]
        public void Visibility_ReleasesLeaseAndClearsStaleUvBeforeReusingLayer(){
            var source=new ConstrainedSurfaceEvaluator(new float[32*16],32,16,1737400,new SurfaceGenerationSettings());
            var compute=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface/SurfaceDetail.compute");
            var mesh=new Mesh{vertices=new Vector3[17*17+4*17]};
            try{
                using(var atlas=new SurfaceDetailAtlas(source,compute,"binding-test",32,1,1024*1024,4*1024*1024))
                using(var binding=new SurfaceDetailBinding(mesh,new SurfaceTileKey(0,18,131000,131000).Child(1,0),16,atlas)){
                    binding.SetVisible(true);Assert.That(binding.TryPublish(2),Is.False);
                    int steps=0;
                    while(atlas.ReadyCount==0){Assert.That(atlas.Step(),Is.True);Assert.That(++steps,Is.LessThan(5000));}
                    Assert.That(binding.TryPublish(2),Is.True);Assert.That(binding.IsBound,Is.True);
                    var uv=new List<Vector4>();mesh.GetUVs(2,uv);
                    Assert.That(uv.Count,Is.EqualTo(mesh.vertexCount));
                    Assert.That(uv[0],Is.EqualTo(new Vector4(17f/34,1f/34,1,3)));
                    Assert.That(uv[16].x,Is.EqualTo(33f/34).Within(1e-6));
                    for(int edge=0;edge<4;edge++){
                        for(int i=0;i<=16;i++){
                            Assert.That(uv[289+edge*17+i],Is.EqualTo(uv[SurfacePatchBuilder.EdgeVertex(edge,i,16)]));
                        }
                    }
                    Assert.That(binding.SetVisible(false),Is.True);mesh.GetUVs(2,uv);
                    Assert.That(uv.Count,Is.EqualTo(mesh.vertexCount),
                        "非表示でもUV2頂点layoutを削除してBRGのMesh bindingを無効化しないこと。");
                    Assert.That(uv,Has.All.EqualTo(Vector4.zero));
                    Assert.That(atlas.TryAcquire(new SurfaceTileKey(0,18,131001,131000),out var other),Is.True);
                    binding.SetVisible(true);Assert.That(binding.TryPublish(4),Is.False);
                    mesh.GetUVs(2,uv);Assert.That(uv,Has.All.EqualTo(Vector4.zero),
                        "再利用された旧layerを読み続けないこと。");
                    other.Dispose();
                }
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void Shader_ExposesSharedNormalAtlasForRendererAndBrg(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/ProceduralSurface.shader");
            var material=new Material(shader);
            try{Assert.That(material.HasProperty("_SurfaceNormalAtlas"),Is.True);}
            finally{UnityEngine.Object.DestroyImmediate(material);}
        }
    }
}
