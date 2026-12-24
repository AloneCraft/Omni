using System;
using System.Collections.Generic;
using System.IO;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.PcgWfc.Dots.Editor{
    /// <summary>
    /// VoidDebris の WebGPU 版 Player を作ります。共有 Editor のビルド対象を切り替えないよう、複製プロジェクトを
    /// <c>-buildTarget WebGL</c> で開いたバッチモードから <see cref="BuildWebGpuCommandLine"/> を呼びます(Tools/Build-PcgWfcPlayer.ps1)。
    /// 描画 API・圧縮・品質はビルドの間だけ変えて戻します。出力は Build/PcgWfc/WebGPU です。
    /// </summary>
    public static class PcgWfcPlayerBuilder{
        private const string LogPrefix="[PcgWfcビルド] ";
        public const string ScenePath="Assets/Omni/Experimental/Demos/VoidDebris/VoidDebris.unity";
        public const string WebGpuOutput="Build/PcgWfc/WebGPU";
        private const string WebGpuQualityLevel="Mobile High";

        public static void BuildWebGpuCommandLine(){
            try{Debug.Log(LogPrefix+BuildWebGpu());EditorApplication.Exit(0);}
            catch(Exception e){Debug.LogError(LogPrefix+"失敗しました: "+e);EditorApplication.Exit(1);}
        }

        public static string BuildWebGpu(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.WebGL){
                throw new InvalidOperationException("ビルド対象が WebGL ではありません(現在: "+EditorUserBuildSettings.activeBuildTarget+")。-buildTarget WebGL で起動してください。");
            }
            bool automatic=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL);
            GraphicsDeviceType[] apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
            WebGLCompressionFormat compression=PlayerSettings.WebGL.compressionFormat;
            bool fallback=PlayerSettings.WebGL.decompressionFallback;
            int maximumMemory=PlayerSettings.WebGL.maximumMemorySize;
            try{
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,new[]{GraphicsDeviceType.WebGPU});
                GraphicsDeviceType[] applied=PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
                if(PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL)||applied.Length!=1||applied[0]!=GraphicsDeviceType.WebGPU){
                    throw new InvalidOperationException("WebGPU 単独の設定を適用できませんでした。");
                }
                PlayerSettings.WebGL.compressionFormat=WebGLCompressionFormat.Gzip;
                PlayerSettings.WebGL.decompressionFallback=true;
                PlayerSettings.WebGL.maximumMemorySize=4096;
                Action restore=RestrictQuality("WebGL",WebGpuQualityLevel);
                try{return Build();}
                finally{restore();}
            }finally{
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,automatic);
                PlayerSettings.WebGL.compressionFormat=compression;
                PlayerSettings.WebGL.decompressionFallback=fallback;
                PlayerSettings.WebGL.maximumMemorySize=maximumMemory;
            }
        }

        private static string Build(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存の Scene があります: "+SceneManager.GetSceneAt(i).path);}
            }
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            for(int pass=1;;pass++){
                string sidecars=Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                AssetDatabase.SaveAssets();
                Debug.Log(LogPrefix+"BRG sidecar を照合しました("+pass+" 回目): "+sidecars);
                if(sidecars.Contains("changed=False")){break;}
                if(pass>=4){throw new InvalidOperationException("BRG sidecar の照合が 4 回で落ち着きません: "+sidecars);}
            }
            if(Directory.Exists(WebGpuOutput)){Directory.Delete(WebGpuOutput,true);}
            Debug.Log(LogPrefix+"WebGPU のビルドを始めます。出力="+WebGpuOutput);
            var scenes=new[]{ScenePath};
            OmniRadialBuildPreparation.Prepare(scenes);
            var request=new OmniBuildShaderRequest{Label="PcgWfcビルド",Target=BuildTarget.WebGL,SkipTerrainDetailShadersWhenNoDetails=true,StripUnclassifiedHidden=true};
            request.RuntimeLookupAssemblies=new HashSet<string>(StringComparer.Ordinal){"Omni.PcgWfc.Dots"};
            request.ScenePaths.Add(ScenePath);
            BuildReport report;
            using(OmniForwardPlusOnlyBuildScope.Begin(BuildTarget.WebGL,scenes))
            using(OmniBuildShaderScope.Begin(request)){
                report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=scenes,locationPathName=WebGpuOutput,target=BuildTarget.WebGL,targetGroup=BuildTargetGroup.WebGL,options=BuildOptions.DetailedBuildReport});
            }
            if(report.summary.result!=BuildResult.Succeeded){
                throw new InvalidOperationException("WebGPU のビルドに失敗しました: "+report.summary.result+" エラー "+report.summary.totalErrors+" 件");
            }
            long total=0;
            foreach(string path in Directory.GetFiles(WebGpuOutput,"*",SearchOption.AllDirectories)){
                if(path.Contains("_BackUpThisFolder_ButDontShipItWithYourGame")){continue;}
                total+=new FileInfo(path).Length;
            }
            return "WebGPU のビルドに成功しました。出力の合計="+(total/1048576.0).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+"MB";
        }

        private static Action RestrictQuality(string platform,string levelName){
            int level=Array.IndexOf(QualitySettings.names,levelName);
            if(level<0){throw new InvalidOperationException("品質「"+levelName+"」がありません。");}
            int[] active=QualitySettings.GetActiveQualityLevelsForPlatform(platform);
            int previousDefault=SetPlatformDefaultQuality(platform,level);
            var excluded=new List<int>();
            try{
                foreach(int index in active){
                    if(index==level){continue;}
                    if(!QualitySettings.TryExcludePlatformAt(platform,index,out Exception error)){throw new InvalidOperationException("品質「"+QualitySettings.names[index]+"」を "+platform+" から外せません: "+error);}
                    excluded.Add(index);
                }
            }catch{Restore(platform,excluded,previousDefault);throw;}
            return ()=>Restore(platform,excluded,previousDefault);
        }

        private static void Restore(string platform,List<int> excluded,int previousDefault){
            foreach(int index in excluded){
                if(!QualitySettings.TryIncludePlatformAt(platform,index,out Exception error)){Debug.LogError(LogPrefix+"品質「"+QualitySettings.names[index]+"」を "+platform+" へ戻せません: "+error);}
            }
            SetPlatformDefaultQuality(platform,previousDefault);
            AssetDatabase.SaveAssets();
        }

        private static int SetPlatformDefaultQuality(string platform,int level){
            var settings=AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if(settings.Length==0){throw new InvalidOperationException("QualitySettings を読めません。");}
            var serialized=new SerializedObject(settings[0]);
            SerializedProperty defaults=serialized.FindProperty("m_PerPlatformDefaultQuality");
            for(int i=0;i<defaults.arraySize;i++){
                SerializedProperty element=defaults.GetArrayElementAtIndex(i);
                if(element.FindPropertyRelative("first").stringValue!=platform){continue;}
                SerializedProperty value=element.FindPropertyRelative("second");
                int previous=value.intValue;value.intValue=level;serialized.ApplyModifiedPropertiesWithoutUndo();
                return previous;
            }
            throw new InvalidOperationException(platform+" の既定の品質が見つかりません。");
        }
    }
}
