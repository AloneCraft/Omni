using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>深度受入専用の隔離projectをビルドする。共有EditorのScene/targetを変更しない。</summary>
public static class RadialDepthAcceptanceBuilder
{
    public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64);
    public static void BuildWeb() => Build(BuildTarget.WebGL);

    private static void Build(BuildTarget target)
    {
        try
        {
            if (!File.Exists("depth-acceptance-project.txt")) throw new InvalidOperationException("Only the isolated acceptance project may be built.");
            if (EditorUserBuildSettings.activeBuildTarget != target) throw new InvalidOperationException("Wrong active target.");
            const string sourcePath="Assets/Omni/Demos/SolarSystem/Shaders/SolarBodyLit.shader";
            string source=File.ReadAllText(sourcePath);
            source=Regex.Replace(source,"#include \"([^\"]+)\"",match =>
            {
                string path=match.Groups[1].Value;
                if(path.StartsWith("Assets/") || path.StartsWith("Packages/")) return match.Value;
                path=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourcePath),path));
                return "#include \""+Path.GetRelativePath(Directory.GetCurrentDirectory(),path).Replace('\\','/')+"\"";
            });
            source=source.Replace("Shader \"Omni/SolarSystem/SolarBodyLit\"","Shader \"Hidden/Omni/DepthAcceptance/Equal\"")
                .Replace("ZTest LEqual","ZTest Equal").Replace("ZWrite On","ZWrite Off");
            File.WriteAllText("Assets/DepthEqual.shader",source);
            AssetDatabase.ImportAsset("Assets/DepthEqual.shader",ImportAssetOptions.ForceSynchronousImport);
            var renderer=ScriptableObject.CreateInstance<UniversalRendererData>();
            renderer.depthPrimingMode=DepthPrimingMode.Forced;
            AssetDatabase.CreateAsset(renderer,"Assets/DepthRenderer.asset");
            var pipeline=UniversalRenderPipelineAsset.Create(renderer);
            AssetDatabase.CreateAsset(pipeline,"Assets/DepthPipeline.asset");
            GraphicsSettings.defaultRenderPipeline=pipeline;
            QualitySettings.renderPipeline=pipeline;
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var camera=new GameObject("Camera").AddComponent<Camera>();
            camera.tag="MainCamera";
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=Color.black;
            var probe=new GameObject("Depth Acceptance").AddComponent<RadialDepthAcceptance>();
            probe.solar=AssetDatabase.LoadAssetAtPath<Shader>(sourcePath);
            probe.equal=AssetDatabase.LoadAssetAtPath<Shader>("Assets/DepthEqual.shader");
            probe.picker=AssetDatabase.LoadAssetAtPath<Shader>("Assets/DepthPicker.shader");
            probe.contract=AssetDatabase.LoadAssetAtPath<Shader>("Assets/RadialDepthContract.shader");
            probe.plane=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Developer/Prototypes/VirtualGeometry/Shaders/RadialScaledPlane.shader");
            probe.mimas=AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Mimas.asset");
            if(probe.solar==null || probe.equal==null || probe.picker==null || probe.contract==null || probe.mimas==null || probe.plane==null) throw new InvalidOperationException("Fixture dependencies missing.");
            EditorSceneManager.SaveScene(scene,"Assets/DepthAcceptance.unity");
            PlayerSettings.companyName="OmniVerification";
            PlayerSettings.productName="RadialDepthAcceptance";
            PlayerSettings.runInBackground=true;
            PlayerSettings.SetUseDefaultGraphicsAPIs(target,false);
            PlayerSettings.SetGraphicsAPIs(target,new[]{target==BuildTarget.WebGL?GraphicsDeviceType.WebGPU:GraphicsDeviceType.Direct3D12});
            if(target==BuildTarget.WebGL)
            {
                PlayerSettings.WebGL.compressionFormat=WebGLCompressionFormat.Disabled;
                PlayerSettings.WebGL.decompressionFallback=false;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.WebGL,ScriptingImplementation.IL2CPP);
            }
            else PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone,ScriptingImplementation.Mono2x);
            AssetDatabase.SaveAssets();
            string output=target==BuildTarget.WebGL?"Build/WebGPU":"Build/Windows/DepthAcceptance.exe";
            BuildReport report=BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes=new[]{"Assets/DepthAcceptance.unity"},target=target,locationPathName=output,options=BuildOptions.Development
            });
            File.WriteAllText("build-"+target+".txt",report.summary.result+" errors="+report.summary.totalErrors+" bytes="+report.summary.totalSize+" time="+report.summary.totalTime);
            if(report.summary.result!=BuildResult.Succeeded) throw new InvalidOperationException("Build failed: "+report.summary.result);
            EditorApplication.Exit(0);
        }
        catch(Exception exception)
        {
            Debug.LogException(exception);
            EditorApplication.Exit(1);
        }
    }
}
