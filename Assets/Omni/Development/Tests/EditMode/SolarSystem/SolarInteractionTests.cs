using System;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.SolarSystem.Tests{
    /// <summary>SolarSystemの連続移動と選択天体まわりの周回を検証する。実OS入力とGPU画像の受入は別に行う。</summary>
    public sealed class SolarInteractionTests{
        [Test] public void ActualPlayerShaderRequestKeepsTerrainAndMinorWithoutUnreferencedGenericMesh(){
            var request=Omni.SolarSystem.Editor.SolarSystemPlayerBuilder.CreateShaderRequest(UnityEditor.BuildTarget.StandaloneWindows64);
            var closure=Omni.Editor.Build.OmniBuildShaderClosure.Compute(request);
            foreach(string name in new[]{"Lit","Simple Lit","Complex Lit","Unlit"}){
                Shader shader=Shader.Find("VirtualGeometry/Universal Render Pipeline/"+name);
                Assert.That(shader,Is.Not.Null,name);
                Assert.That(closure.Classify(shader),Is.EqualTo(Omni.Editor.Build.OmniBuildShaderClosure.Decision.Strip),name);
            }
            Shader minor=Shader.Find("Omni/SolarSystem/SelectedMinor");
            Material terrain=UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Omni/Demos/SolarSystem/Materials/SolarTerrain.mat");
            Assert.That(minor,Is.Not.Null);Assert.That(terrain,Is.Not.Null);
            Assert.That(closure.Classify(minor),Is.EqualTo(Omni.Editor.Build.OmniBuildShaderClosure.Decision.Keep));
            Assert.That(closure.Classify(terrain.shader),Is.EqualTo(Omni.Editor.Build.OmniBuildShaderClosure.Decision.Keep));
            TestContext.WriteLine("Actual Solar Player closure: selected minor and terrain kept; four unreferenced generic VG shaders stripped.");
        }

        private sealed class Bodies:SolarSystemCameraController.IBodyState{
            public L.Vector3 Position(SolarBody body)=>SolarSystemMath.Vector((int)body*1e11,0,0);
            public double Radius(SolarBody body)=>1e6;
        }

        private sealed class MeshProbe:ISolarSurfaceProbe,ISolarMeshSurfaceProbe,ISolarBodyFrames{
            public SolarMeshGroundStatus Status=SolarMeshGroundStatus.Hit;public bool BoundAvailable=true;
            public bool IsMeshBody(SolarBody body)=>body==SolarBody.Phobos;
            public SolarMeshGroundStatus SampleMesh(SolarBody body,Double3 direction,out double radius){radius=this.Status==SolarMeshGroundStatus.Hit?1000:1100;return this.Status;}
            public bool TryMeshUpperBound(SolarBody body,out double radius){radius=this.BoundAvailable?1100:double.NaN;return this.BoundAvailable;}
            public bool CanLand(SolarBody body)=>this.BoundAvailable;
            public bool IsSurfaceBody(SolarBody body)=>this.BoundAvailable&&this.IsMeshBody(body);
            public bool TryGroundRadius(SolarBody body,Double3 direction,out double radius)=>this.SampleMesh(body,direction,out radius)==SolarMeshGroundStatus.Hit;
            public double EyeHeightMeters=>2;public bool NavigationReady=>this.BoundAvailable;public bool Settled=>true;
            public double MeanAlbedo(SolarBody body)=>.3;
            public System.Collections.Generic.IReadOnlyList<Double3> LandingSites(SolarBody body)=>null;
            public Matrix3 BodyToWorld(SolarBody body)=>new Matrix3(1,0,0,0,1,0,0,0,1);
        }
        [Test] public void MeshMissDoesNotBecomeMeasuredAltitudeAndReleaseWorksWhenUnavailable(){
            var bodies=new Bodies();var probe=new MeshProbe();var camera=new SolarSystemCameraController{Surface=probe,Frames=probe};
            var offset=new Double3(0,0,-1200);
            Assert.That(camera.AltitudeAbove(SolarBody.Phobos,offset,bodies),Is.EqualTo(200).Within(1e-9));
            foreach(var status in new[]{SolarMeshGroundStatus.Miss,SolarMeshGroundStatus.Unavailable}){
                probe.Status=status;
                Assert.That(camera.TryGroundRadius(SolarBody.Phobos,offset,out double safety),Is.True);
                Assert.That(safety,Is.EqualTo(1100),"安全床には上界を使用する");
                Assert.That(double.IsNaN(camera.AltitudeAbove(SolarBody.Phobos,offset,bodies)),Is.True,"上界を実測高度として表示しない");
            }
            camera.PlaceRelative(SolarBody.Phobos,new Double3(0,0,-4e6),bodies);
            var position=camera.Position;var rotation=camera.Rotation;probe.BoundAvailable=false;
            camera.Update(new SolarSystemInputSnapshot{Release=true,DeltaTime=0},bodies);
            Assert.That(camera.CurrentMode,Is.EqualTo(SolarSystemCameraController.Mode.Free));
            Assert.That(camera.Position,Is.EqualTo(position));Assert.That(camera.Rotation,Is.EqualTo(rotation));
        }

        [Test] public void RetargetAndLongApproachKeepExactStartingPose(){
            var bodies=new Bodies();var camera=new SolarSystemCameraController();
            var start=SolarSystemMath.Vector(9e11,2e6,-3e6);var rotation=Quaternion.Euler(12,25,3);
            camera.Place(start,rotation);rotation=camera.Rotation;
            camera.TravelTo(SolarBody.Earth,new Double3(0,0,-4e6),bodies,8);
            Assert.That(camera.Position,Is.EqualTo(start));Assert.That(camera.Rotation,Is.EqualTo(rotation));
            camera.Update(new SolarSystemInputSnapshot{DeltaTime=.1f},bodies);
            double firstStep=SolarSystemMath.Difference(camera.Position,start).Length;
            Assert.That(firstStep,Is.GreaterThan(0).And.LessThan(SolarSystemMath.Difference(start,bodies.Position(SolarBody.Earth)).Length*.01));
            start=camera.Position;rotation=camera.Rotation;
            camera.TravelTo(SolarBody.Moon,new Double3(0,0,-4e6),bodies);
            Assert.That(camera.Position,Is.EqualTo(start));Assert.That(camera.Rotation,Is.EqualTo(rotation));
        }

        [Test] public void OrbitTakesOverTravelAroundSelectedBodyAndKeepsDistance(){
            var bodies=new Bodies();var camera=new SolarSystemCameraController();
            camera.Place(SolarSystemMath.Add(bodies.Position(SolarBody.Moon),SolarSystemMath.Vector(2e7,3e7,4e7)),Quaternion.Euler(4,10,0));
            camera.TravelTo(SolarBody.Earth,new Double3(0,0,-4e6),bodies);
            var start=camera.Position;var rotation=camera.Rotation;
            camera.FollowFromCurrent(SolarBody.Moon,bodies);
            Assert.That(camera.Position,Is.EqualTo(start));Assert.That(camera.Rotation,Is.EqualTo(rotation));
            double radius=SolarSystemMath.Difference(start,bodies.Position(SolarBody.Moon)).Length;
            camera.Update(new SolarSystemInputSnapshot{OrbitDelta=new Vector2(18,7)},bodies);
            Assert.That(camera.Target,Is.EqualTo(SolarBody.Moon));Assert.That(camera.Position,Is.Not.EqualTo(start));
            Assert.That(SolarSystemMath.Difference(camera.Position,bodies.Position(SolarBody.Moon)).Length,Is.EqualTo(radius).Within(.0001));
        }

        [Test] public void BundledJapaneseFontDoesNotDependOnOperatingSystem(){
            Assert.That(Resources.Load<Font>("SolarSystem/NotoSansCJKjp-Regular"),Is.Not.Null);
            Assert.That(SolarSystemFonts.Japanese,Is.SameAs(Resources.Load<Font>("SolarSystem/NotoSansCJKjp-Regular")));
            var definition=SolarSystemFonts.DefinitionFor(SolarLanguage.Japanese);
            Assert.That(definition.fontAsset,Is.Not.Null);
            Assert.That(UnityEditor.AssetDatabase.GetAssetPath(definition.fontAsset.material),Is.EqualTo(Omni.SolarSystem.Editor.SolarSystemHudFontBuilder.AssetPath),"Font Material must survive Scene/Play transitions as a saved subasset");
            Assert.That(SolarSystemFonts.For(SolarLanguage.English),Is.SameAs(SolarSystemFonts.For(SolarLanguage.Japanese)));
            Assert.That(definition.fontAsset.TryAddCharacters("地球を探索 日本語",out string missing),Is.True,missing);
        }
        [TestCase("Windows","SolarSystem_Data/StreamingAssets")]
        [TestCase("WebGPU","StreamingAssets")]
        public void DistributionPackFilterKeepsInputsAndOtherOutputFiles(string platform,string streamingPath){
            string project=System.IO.Path.GetFullPath("Temp/SolarPackFilter-"+Guid.NewGuid().ToString("N"));
            try{
                string source=System.IO.Path.Combine(project,"Assets/StreamingAssets/MoonPacks/test.otp");
                string output=System.IO.Path.Combine(project,"Build",platform);
                string copy=System.IO.Path.Combine(output,streamingPath,"MoonPacks/test.otp");
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(source));System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(copy));
                byte[] bytes={1,4,9,16};System.IO.File.WriteAllBytes(source,bytes);System.IO.File.WriteAllBytes(copy,bytes);
                System.IO.File.WriteAllText(System.IO.Path.Combine(output,"keep.txt"),"keep");
                Assert.That(Omni.SolarSystem.Editor.SolarBuildPackFilter.ExcludeCopiedPacks(project,output),Is.EqualTo(1));
                Assert.That(System.IO.File.ReadAllBytes(source),Is.EqualTo(bytes));Assert.That(System.IO.File.Exists(copy),Is.False);
                Assert.That(System.IO.File.ReadAllText(System.IO.Path.Combine(output,"keep.txt")),Is.EqualTo("keep"));
                StringAssert.Contains("test.otp",System.IO.File.ReadAllText(System.IO.Path.Combine(output,Omni.SolarSystem.Editor.SolarBuildPackFilter.ManifestName)));
                Assert.Throws<InvalidOperationException>(()=>Omni.SolarSystem.Editor.SolarBuildPackFilter.ExcludeCopiedPacks(project,System.IO.Path.Combine(project,"Assets")));
                Assert.That(System.IO.File.ReadAllBytes(source),Is.EqualTo(bytes));
            }finally{
                if(!project.StartsWith(System.IO.Path.GetFullPath("Temp")+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){throw new InvalidOperationException("Test cleanup escaped Temp.");}
                if(System.IO.Directory.Exists(project)){System.IO.Directory.Delete(project,true);}
            }
        }

        [Test] public void DistributionPackFilterRejectsMismatchBeforeDeletingAnything(){
            string project=System.IO.Path.GetFullPath("Temp/SolarPackFilter-"+Guid.NewGuid().ToString("N"));
            try{
                string source=System.IO.Path.Combine(project,"Assets/StreamingAssets/MoonPacks/test.otp"),output=System.IO.Path.Combine(project,"Build/WebGPU");
                string copy=System.IO.Path.Combine(output,"StreamingAssets/MoonPacks/test.otp");
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(source));System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(copy));
                System.IO.File.WriteAllBytes(source,new byte[]{1});System.IO.File.WriteAllBytes(copy,new byte[]{2});
                Assert.Throws<InvalidOperationException>(()=>Omni.SolarSystem.Editor.SolarBuildPackFilter.ExcludeCopiedPacks(project,output));
                Assert.That(System.IO.File.ReadAllBytes(source),Is.EqualTo(new byte[]{1}));Assert.That(System.IO.File.ReadAllBytes(copy),Is.EqualTo(new byte[]{2}));
                Assert.That(System.IO.File.Exists(System.IO.Path.Combine(output,Omni.SolarSystem.Editor.SolarBuildPackFilter.ManifestName)),Is.False);
            }finally{
                if(!project.StartsWith(System.IO.Path.GetFullPath("Temp")+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){throw new InvalidOperationException("Test cleanup escaped Temp.");}
                if(System.IO.Directory.Exists(project)){System.IO.Directory.Delete(project,true);}
            }
        }

        [Test] public void WebGpuDiskRestorePreservesOtherChanges(){
            const string before="  - m_BuildTarget: WebGLSupport\n    m_APIs: 0b000000i\n    m_Automatic: 0\n  webGLCompressionFormat: 0\n  webGLDecompressionFallback: 0\n  webGLMaximumMemorySize: 2048\n  unrelated: old\n";
            string current=before.Replace("0b000000i","1c000000i").Replace("webGLCompressionFormat: 0","webGLCompressionFormat: 1")
                .Replace("webGLDecompressionFallback: 0","webGLDecompressionFallback: 1").Replace("webGLMaximumMemorySize: 2048","webGLMaximumMemorySize: 4096").Replace("unrelated: old","unrelated: new");
            var original=Omni.SolarSystem.Editor.SolarWebGpuSettingsRestore.ReadValues(before);
            Assert.That(Omni.SolarSystem.Editor.SolarWebGpuSettingsRestore.RestoreText(current,original),Is.EqualTo(before.Replace("unrelated: old","unrelated: new")));
        }
        
        [Test] public void WebGpuDiskRestoreRejectsUnknownOwnedValue(){
            const string before="  - m_BuildTarget: WebGLSupport\n    m_APIs: 0b000000i\n    m_Automatic: 0\n  webGLCompressionFormat: 1\n  webGLDecompressionFallback: 0\n  webGLMaximumMemorySize: 2048\n";
            var original=Omni.SolarSystem.Editor.SolarWebGpuSettingsRestore.ReadValues(before);
            Assert.Throws<System.IO.InvalidDataException>(()=>Omni.SolarSystem.Editor.SolarWebGpuSettingsRestore.RestoreText(before.Replace("webGLMaximumMemorySize: 2048","webGLMaximumMemorySize: 3072"),original));
        }
        
        [Test] public void WebGpuDiskRestoreIsAtomicAndRepeatableForOwnedFile(){
            string project=System.IO.Path.GetFullPath("Temp/SolarSettingsTest-"+Guid.NewGuid().ToString("N"));
            const string before="  - m_BuildTarget: WebGLSupport\n    m_APIs: 0b000000i\n    m_Automatic: 0\n  webGLCompressionFormat: 1\n  webGLDecompressionFallback: 0\n  webGLMaximumMemorySize: 2048\n  unrelated: old\n";
            try{
                string settings=System.IO.Path.Combine(project,"ProjectSettings","ProjectSettings.asset");System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(settings));System.IO.File.WriteAllText(settings,before);
                var restore=Omni.SolarSystem.Editor.SolarWebGpuSettingsRestore.Capture(project);
                System.IO.File.WriteAllText(settings,before.Replace("webGLMaximumMemorySize: 2048","webGLMaximumMemorySize: 4096").Replace("unrelated: old","unrelated: new"));
                restore.Dispose();restore.Dispose();
                Assert.That(System.IO.File.ReadAllText(settings),Is.EqualTo(before.Replace("unrelated: old","unrelated: new")));
            }finally{
                if(!project.StartsWith(System.IO.Path.GetFullPath("Temp")+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){throw new InvalidOperationException("Cleanup escaped Temp");}
                if(System.IO.Directory.Exists(project)){System.IO.Directory.Delete(project,true);}
            }
        }

    }
}
