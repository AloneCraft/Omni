using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.PlanetSurface.Tests{
    /// <summary>build data profileが正本から決定的に派生し、別profileの基礎データを梱包しないことを検査します(月の定義・全球標高・カラー)。</summary>
    public sealed class PlanetSurfaceBuildDataProfileTests{
        private const string SourceDefinition="Assets/Omni/Demos/PlanetSurface/Configuration/MoonProcedural.asset";
        private const string SourceHeight="Assets/Omni/Demos/PlanetSurface/Data/lola-5760x2880-meters.bytes";
        private const string SourceAlbedo="Assets/Omni/Demos/PlanetSurface/Textures/LrocGlobal4k.png";
        private const string Root="Assets/Radial/PlanetSurfaceBuild/WebGpuStandard/";
        private const string WebDefinition=Root+"MoonProcedural.WebGpu.asset";
        private const string WebHeight=Root+"MoonHeight2880x1440-meters.bytes";
        private const string WebAlbedo=Root+"MoonAlbedo2k.png";

        [Test]
        public void WebGpuProfile_DerivesLowFrequencyDataAndDependsOnlyOnSelectedAssets(){
            Type pipeline=FindPipeline();
            MethodInfo prepare=pipeline.GetMethod("PrepareWebGpuStaging",BindingFlags.Public|BindingFlags.Static);
            Assert.That(prepare,Is.Not.Null);
            Assert.DoesNotThrow(()=>prepare.Invoke(null,null));

            var desktop=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(SourceDefinition);
            var web=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(WebDefinition);
            Assert.That(desktop,Is.Not.Null);Assert.That(web,Is.Not.Null);
            Assert.That(web.BodyId,Is.EqualTo(desktop.BodyId));
            Assert.That(web.RadiusMeters,Is.EqualTo(desktop.RadiusMeters));
            Assert.That(web.HeightWidth,Is.EqualTo(2880));Assert.That(web.HeightHeight,Is.EqualTo(1440));
            Assert.That(web.Generation.Seed,Is.EqualTo(desktop.Generation.Seed));
            Assert.That(web.Generation.AlgorithmVersion,Is.EqualTo(desktop.Generation.AlgorithmVersion));
            Assert.That(web.Generation.LargestDetailMeters,Is.EqualTo(desktop.Generation.LargestDetailMeters));
            Assert.That(web.Generation.ReliefRatio,Is.EqualTo(desktop.Generation.ReliefRatio));
            Assert.That(web.Generation.BandCount,Is.EqualTo(desktop.Generation.BandCount));
            Assert.That(AssetDatabase.GetAssetPath(web.BaseHeight),Is.EqualTo(WebHeight));
            Assert.That(AssetDatabase.GetAssetPath(web.BaseAlbedo),Is.EqualTo(WebAlbedo));
            Assert.That(new FileInfo(WebHeight).Length,Is.EqualTo(2880L*1440*4));
            Assert.That(web.BaseAlbedo.width,Is.EqualTo(2048));Assert.That(web.BaseAlbedo.height,Is.EqualTo(1024));
            Assert.That(Hash(WebHeight),Is.EqualTo(web.BaseDataHash));

            var sourceValues=desktop.BaseHeight.GetData<float>();var webValues=web.BaseHeight.GetData<float>();
            for(int y=0;y<1440;y+=137){for(int x=0;x<2880;x+=251){
                int sx=x*2,sy=y*2;
                float expected=(sourceValues[sy*5760+sx]+sourceValues[sy*5760+sx+1]+
                    sourceValues[(sy+1)*5760+sx]+sourceValues[(sy+1)*5760+sx+1])*0.25f;
                Assert.That(BitConverter.SingleToInt32Bits(webValues[y*2880+x]),Is.EqualTo(BitConverter.SingleToInt32Bits(expected)),
                    $"2x2 low-pass mismatch at {x},{y}");
            }}

            AssertProfileDependencies(WebDefinition);
            string manifest=File.ReadAllText("ExternalData/PlanetSurface/base-data.manifest.json");
            StringAssert.Contains("webgpu-standard",manifest);StringAssert.Contains("box-2x2-float32-v1",manifest);
        }

        [Test]
        public void ProfileDependencyValidator_RejectsCrossProfileAssets(){
            MethodInfo validate=FindPipeline().GetMethod("ValidateProfileAssetPaths",BindingFlags.Public|BindingFlags.Static);
            Assert.That(validate,Is.Not.Null);
            string[] valid={WebDefinition,WebHeight,WebAlbedo};
            Assert.DoesNotThrow(()=>validate.Invoke(null,new object[]{valid,true}));
            var error=Assert.Throws<TargetInvocationException>(()=>validate.Invoke(null,new object[]{valid.Append(SourceHeight).ToArray(),true}));
            Assert.That(error.InnerException,Is.TypeOf<InvalidOperationException>());
        }

        private static Type FindPipeline(){
            Type type=UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies().Select(a=>a.GetType("Omni.PlanetSurface.Editor.PlanetSurfaceBuildDataPipeline"))
                .FirstOrDefault(t=>t!=null);
            Assert.That(type,Is.Not.Null,"build data profile pipelineが必要です。");return type;
        }
        private static void AssertProfileDependencies(string definition){
            Assert.That(File.Exists(definition),Is.True,definition);
            string[] dependencies=AssetDatabase.GetDependencies(definition,true).Select(p=>p.Replace((char)92,(char)47)).ToArray();
            CollectionAssert.Contains(dependencies,WebDefinition);
            CollectionAssert.Contains(dependencies,WebHeight);CollectionAssert.Contains(dependencies,WebAlbedo);
            CollectionAssert.DoesNotContain(dependencies,SourceDefinition);
            CollectionAssert.DoesNotContain(dependencies,SourceHeight);CollectionAssert.DoesNotContain(dependencies,SourceAlbedo);
        }
        private static string Hash(string path){
            using(var stream=File.OpenRead(path))using(var sha=SHA256.Create()){
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",string.Empty).ToLowerInvariant();
            }
        }
    }
}
