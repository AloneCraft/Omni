using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.PlanetSurface.Tests{
    /// <summary>build data profileが正本から決定的に派生し、別profileの基礎データを梱包しないことを検査します。</summary>
    public sealed class PlanetSurfaceBuildDataProfileTests{
        private const string SourceDefinition="Assets/Omni/Demo/EarthToMoon/Configuration/PlanetSurface/MoonProcedural.asset";
        private const string SourceMaterial="Assets/Omni/Demo/EarthToMoon/Materials/PlanetSurface/MoonProcedural.mat";
        private const string SourceHeight="Assets/Omni/Demo/EarthToMoon/SurfaceTrial/Data/lola-5760x2880-meters.bytes";
        private const string SourceAlbedo="Assets/Omni/Demo/EarthToMoon/SurfaceTrial/Textures/LrocGlobal4k.png";
        private const string Root="Assets/OmniUserData/Generated/PlanetSurfaceBuild/WebGpuStandard/";
        private const string WebDefinition=Root+"MoonProcedural.WebGpu.asset";
        private const string WebMaterial=Root+"MoonProcedural.WebGpu.mat";
        private const string WebHeight=Root+"MoonHeight2880x1440-meters.bytes";
        private const string WebAlbedo=Root+"MoonAlbedo2k.png";
        private const string VerificationScene=Root+"MoonSurfaceVerification.WebGpu.unity";
        private const string EarthToMoonScene=Root+"EarthToMoon.WebGpu.unity";

        [Test]
        public void WebGpuProfile_DerivesLowFrequencyDataAndStagesOnlySelectedAssets(){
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

            AssertProfileDependencies(VerificationScene);
            AssertProfileDependencies(EarthToMoonScene);
            Scene staged=EditorSceneManager.OpenScene(VerificationScene,OpenSceneMode.Additive);
            try{
                MoonSurfaceVerification verification=staged.GetRootGameObjects()
                    .SelectMany(root=>root.GetComponentsInChildren<MoonSurfaceVerification>(true)).Single();
                var serialized=new SerializedObject(verification);
                Assert.That(serialized.FindProperty("webGpuBudget").boolValue,Is.True,
                    "WebGPU staging Sceneは128MiB/512 patch品質プロファイルを明示します。");
            }finally{EditorSceneManager.CloseScene(staged,true);}
            string manifest=File.ReadAllText("ExternalData/PlanetSurface/base-data.manifest.json");
            StringAssert.Contains("webgpu-standard",manifest);StringAssert.Contains("box-2x2-float32-v1",manifest);
        }

        [Test]
        public void ProfileDependencyValidator_RejectsCrossProfileAssets(){
            MethodInfo validate=FindPipeline().GetMethod("ValidateProfileAssetPaths",BindingFlags.Public|BindingFlags.Static);
            Assert.That(validate,Is.Not.Null);
            string[] valid={WebDefinition,WebMaterial,WebHeight,WebAlbedo};
            Assert.DoesNotThrow(()=>validate.Invoke(null,new object[]{valid,true}));
            var error=Assert.Throws<TargetInvocationException>(()=>validate.Invoke(null,new object[]{valid.Append(SourceHeight).ToArray(),true}));
            Assert.That(error.InnerException,Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void Commands_ExposePreparationAndEarthToMoonWebGpuBuild(){
            Type builder=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Omni.PlanetSurface.Editor.PlanetSurfaceVerificationBuilder"))
                .FirstOrDefault(t=>t!=null);
            Assert.That(builder,Is.Not.Null);
            Assert.That(builder.GetMethod("BuildEarthToMoonWebGpu",BindingFlags.Public|BindingFlags.Static),Is.Not.Null);
            string wrapper=File.ReadAllText("Tools/Invoke-PlanetSurfaceVerification.ps1");
            StringAssert.Contains("prepare-webgpu-data",wrapper);StringAssert.Contains("build-earth-webgpu",wrapper);
        }

        [Test]
        public void VerificationBuild_UsesReleaseAndCleanCacheForAuthoritativePackedAssetReport(){
            Type builder=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Omni.PlanetSurface.Editor.PlanetSurfaceVerificationBuilder"))
                .FirstOrDefault(t=>t!=null);
            Assert.That(builder,Is.Not.Null);
            MethodInfo optionsMethod=builder.GetMethod("GetAuthoritativeBuildOptions",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(optionsMethod,Is.Not.Null,"最終packed assetを検査するbuild option契約が必要です。");
            var options=(BuildOptions)optionsMethod.Invoke(null,null);
            Assert.That((options&BuildOptions.Development)==0,Is.True,
                "性能と終了時GPU検証へDevelopment PlayerConnectionを混在させません。");
            Assert.That((options&BuildOptions.CleanBuildCache)!=0,Is.True,
                "増分buildの空BuildReportを根拠にせず、Player Dataを再生成する必要があります。");
        }

        private static Type FindPipeline(){
            Type type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Omni.PlanetSurface.Editor.PlanetSurfaceBuildDataPipeline"))
                .FirstOrDefault(t=>t!=null);
            Assert.That(type,Is.Not.Null,"build data profile pipelineが必要です。");return type;
        }
        private static void AssertProfileDependencies(string scene){
            Assert.That(File.Exists(scene),Is.True,scene);
            string[] dependencies=AssetDatabase.GetDependencies(scene,true).Select(p=>p.Replace('\\','/')).ToArray();
            CollectionAssert.Contains(dependencies,WebDefinition);CollectionAssert.Contains(dependencies,WebMaterial);
            CollectionAssert.Contains(dependencies,WebHeight);CollectionAssert.Contains(dependencies,WebAlbedo);
            CollectionAssert.DoesNotContain(dependencies,SourceDefinition);CollectionAssert.DoesNotContain(dependencies,SourceMaterial);
            CollectionAssert.DoesNotContain(dependencies,SourceHeight);CollectionAssert.DoesNotContain(dependencies,SourceAlbedo);
        }
        private static string Hash(string path){
            using(var stream=File.OpenRead(path))using(var sha=SHA256.Create()){
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",string.Empty).ToLowerInvariant();
            }
        }
    }
}
