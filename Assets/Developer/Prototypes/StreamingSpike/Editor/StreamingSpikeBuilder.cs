using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.StreamingSpike.Editor{
    /// <summary>
    /// StreamingSpike の WebGPU Player を作る（Tools/Build-StreamingSpike.ps1 から -buildTarget WebGL のバッチで呼ぶ）。
    /// -executeMethod Omni.StreamingSpike.Editor.StreamingSpikeBuilder.BuildWebGpuCommandLine（-quit は付けない。成功 0、失敗 1）。
    /// 検証は UnityWebRequest とブラウザの挙動なので、製品の Radial/URP 経路は使わない最小の Scene（Camera と StreamingSpike だけ）を生成して焼く。
    /// </summary>
    public static class StreamingSpikeBuilder{
        public const string SceneFolder="Assets/StreamingSpike_Generated";
        public const string ScenePath=SceneFolder+"/StreamingSpike.unity";
        public const string Output="Build/StreamingSpike/WebGPU";

        public static void BuildWebGpuCommandLine(){
            try{Debug.Log("[StreamingSpike] "+BuildWebGpu());EditorApplication.Exit(0);}
            catch(Exception e){Debug.LogError("[StreamingSpike] build failed: "+e);EditorApplication.Exit(1);}
        }

        public static string BuildWebGpu(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.WebGL){throw new InvalidOperationException("active build target is "+EditorUserBuildSettings.activeBuildTarget+" (need -buildTarget WebGL)");}
            CreateScene();
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,new[]{UnityEngine.Rendering.GraphicsDeviceType.WebGPU});
            // 環境変数 SPIKE_COMPRESSION=brotli で Brotli＋展開のフォールバック（GitHub Pages のように Content-Encoding を付けない配信向け）。既定は無圧縮。
            bool brotli=string.Equals(Environment.GetEnvironmentVariable("SPIKE_COMPRESSION"),"brotli",StringComparison.OrdinalIgnoreCase);
            PlayerSettings.WebGL.compressionFormat=brotli?WebGLCompressionFormat.Brotli:WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.decompressionFallback=brotli;
            PlayerSettings.WebGL.maximumMemorySize=2048;
            PlayerSettings.productName="StreamingSpike";
            PlayerSettings.companyName="Omni";
            UnityEditor.WebGL.UserBuildSettings.codeOptimization=UnityEditor.WebGL.WasmCodeOptimization.BuildTimes;
            if(Directory.Exists(Output)){Directory.Delete(Output,true);}
            BuildReport report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{ScenePath},locationPathName=Output,target=BuildTarget.WebGL,targetGroup=BuildTargetGroup.WebGL,options=BuildOptions.None});
            if(report.summary.result!=BuildResult.Succeeded){throw new InvalidOperationException("result="+report.summary.result+" errors="+report.summary.totalErrors);}
            return "built "+Output+" size="+report.summary.totalSize+" time="+report.summary.totalTime;
        }

        public static void CreateScene(){
            Directory.CreateDirectory(SceneFolder);
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var camera=new GameObject("Camera").AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(0.08f,0.1f,0.14f);
            new GameObject("StreamingSpike").AddComponent<StreamingSpike>();
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new IOException("シーンを保存できませんでした。 " + ScenePath);
        }
    }
}
