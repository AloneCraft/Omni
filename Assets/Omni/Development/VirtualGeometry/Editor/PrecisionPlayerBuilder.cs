using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// 月の接触・平面の精度シーンの Player（Windows D3D12 単独、WebGPU 単独）を作る。<c>CosmicScalePlayerBuilder</c> と同じ手順:
    /// ビルドの間だけ描画 API と品質を 1 つにし、終わったら戻す。BRG sidecar を照合し、使わないシェーダーを間引く。
    /// VG は Forward+、Depth Priming 無効、MSAA なし、他の Renderer Feature なしの URP 資産でだけ描く。Editor では Scene を開くと Omni が URP 資産を差し替える
    /// （OmniScenePipelineRequirements）が、Player にはその仕組みが無いので、ビルドの間だけ、残した品質の URP 資産を
    /// <see cref="ScaleComparisonPipeline"/> の VG 対応資産へ差し替える。
    /// 隔離したクローンの batchmode から呼ぶ（<c>Tools/Build-PrecisionPlayer.ps1</c>）。出力は Build/PrecisionScenes/Windows/PrecisionScenes.exe と Build/PrecisionScenes/WebGPU、内訳は build-report.json。
    /// 受入は出力した Player を <c>-precision-acceptance moon|plane</c>（<see cref="PrecisionPlayerAcceptance"/>）で起動する。
    /// </summary>
    public static class PrecisionPlayerBuilder{
        private const string LogPrefix="[精度シーンのビルド] ";
        public const string WindowsOutput="Build/PrecisionScenes/Windows/PrecisionScenes.exe";
        public const string WebGpuOutput="Build/PrecisionScenes/WebGPU";
        public const long WebGpuSizeLimitBytes=200L*1024*1024;
        public const string WindowsQualityLevel="PC High";
        public const string WebGpuQualityLevel="Mobile High";
        public static readonly string[] ScenePaths={MoonContactSceneBuilder.ScenePath,PlanePrecisionSceneBuilder.ScenePath,MeshPlayerSceneBuilder.ScenePath};

        public static void BuildWindowsCommandLine(){Run(BuildWindows);}
        public static void BuildWebGpuCommandLine(){Run(BuildWebGpu);}

        private static void Run(Func<string> build){
            try{Debug.Log(LogPrefix+build());EditorApplication.Exit(0);}
            catch(Exception e){Debug.LogError(LogPrefix+"失敗しました: "+e);EditorApplication.Exit(1);}
        }

        public static string BuildWindows(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64){
                throw new InvalidOperationException("ビルド対象が Windows ではありません（現在: "+EditorUserBuildSettings.activeBuildTarget+"）。-buildTarget Win64 で起動してください。");
            }
            bool automatic=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64);
            GraphicsDeviceType[] apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            try{
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D12});
                using(UseVirtualGeometryPipeline("Standalone",WindowsQualityLevel)){
                    return Build(WindowsOutput,Path.GetDirectoryName(WindowsOutput),BuildTarget.StandaloneWindows64,BuildTargetGroup.Standalone,0);
                }
            }finally{
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,automatic);
                AssetDatabase.SaveAssets();
            }
        }

        public static string BuildWebGpu(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.WebGL){
                throw new InvalidOperationException("ビルド対象が WebGL ではありません（現在: "+EditorUserBuildSettings.activeBuildTarget+"）。-buildTarget WebGL で起動してください。");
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
                PlayerSettings.WebGL.compressionFormat=WebGLCompressionFormat.Brotli;
                PlayerSettings.WebGL.decompressionFallback=true;
                PlayerSettings.WebGL.maximumMemorySize=4096;
                using(UseVirtualGeometryPipeline("WebGL",WebGpuQualityLevel)){
                    return Build(WebGpuOutput,WebGpuOutput,BuildTarget.WebGL,BuildTargetGroup.WebGL,WebGpuSizeLimitBytes);
                }
            }finally{
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,automatic);
                PlayerSettings.WebGL.compressionFormat=compression;
                PlayerSettings.WebGL.decompressionFallback=fallback;
                PlayerSettings.WebGL.maximumMemorySize=maximumMemory;
                AssetDatabase.SaveAssets();
            }
        }

        private static string Build(string location,string folder,BuildTarget target,BuildTargetGroup group,long sizeLimit){
            PrepareScenes();
            if(Directory.Exists(folder)){Directory.Delete(folder,true);}
            Debug.Log(LogPrefix+target+" のビルドを始めます。出力="+location);
            OmniRadialBuildPreparation.Prepare(ScenePaths);
            var request=new OmniBuildShaderRequest{Label="精度シーンのビルド",Target=target,SkipTerrainDetailShadersWhenNoDetails=true,StripUnclassifiedHidden=true};
            foreach(string scene in ScenePaths){request.ScenePaths.Add(scene);}
            BuildReport report;
            using(OmniBuildShaderScope.Begin(request)){
                report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=ScenePaths,locationPathName=location,target=target,targetGroup=group,options=BuildOptions.None});
            }
            if(report.summary.result!=BuildResult.Succeeded){
                throw new InvalidOperationException(target+" のビルドに失敗しました: "+report.summary.result+" エラー "+report.summary.totalErrors+" 件");
            }
            long total=FolderBytes(folder);
            File.WriteAllText(Path.Combine(folder,"build-report.json"),"{\n  \"target\": \""+target+"\",\n  \"outputBytes\": "+total+",\n  \"limitBytes\": "+sizeLimit+"\n}\n",new UTF8Encoding(false));
            string result=target+" のビルドに成功しました。出力の合計="+(total/1048576.0).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+"MB";
            if(sizeLimit>0&&total>=sizeLimit){throw new InvalidOperationException(result+"。上限（"+sizeLimit/1048576+"MB）を超えています。");}
            return result;
        }

        // 各 Scene を開いて BRG sidecar を今のビルド対象で照合し直す（依存ハッシュはビルド対象で変わる）。変更がなくなるまで繰り返す。
        private static void PrepareScenes(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存の Scene があります: "+SceneManager.GetSceneAt(i).path);}
            }
            foreach(string path in ScenePaths){
                EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
                for(int pass=1;;pass++){
                    string sidecars=global::Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                    AssetDatabase.SaveAssets();
                    Debug.Log(LogPrefix+path+" の BRG sidecar を照合しました（"+pass+" 回目）: "+sidecars);
                    if(sidecars.Contains("changed=False")){break;}
                    if(pass>=4){throw new InvalidOperationException("BRG sidecar の照合が 4 回で落ち着きません: "+sidecars);}
                }
            }
        }

        /// <summary>
        /// ビルドの間だけ、品質を <paramref name="levelName"/> の 1 つにし、その URP 資産を VG 対応資産（<see cref="ScaleComparisonPipeline"/>）へ差し替える。
        /// Dispose で、品質の一覧・既定・URP 資産を元へ戻して保存する。
        /// </summary>
        private static IDisposable UseVirtualGeometryPipeline(string platform,string levelName){
            UniversalRenderPipelineAsset pipeline=CreateBuildPipeline();
            int level=Array.IndexOf(QualitySettings.names,levelName);
            if(level<0){throw new InvalidOperationException("品質「"+levelName+"」がありません。");}
            RenderPipelineAsset previousAsset=QualitySettings.GetRenderPipelineAssetAt(level);
            int[] active=QualitySettings.GetActiveQualityLevelsForPlatform(platform);
            int previousDefault=SetPlatformDefaultQuality(platform,level);
            var excluded=new List<int>();
            try{
                foreach(int index in active){
                    if(index==level){continue;}
                    if(!QualitySettings.TryExcludePlatformAt(platform,index,out Exception error)){throw new InvalidOperationException("品質「"+QualitySettings.names[index]+"」を "+platform+" から外せません: "+error);}
                    excluded.Add(index);
                }
                SetLevelPipeline(level,pipeline);
            }catch{Restore(platform,level,excluded,previousDefault,previousAsset);throw;}
            return new Restorer(()=>Restore(platform,level,excluded,previousDefault,previousAsset));
        }

        private sealed class Restorer:IDisposable{
            private Action restore;
            public Restorer(Action restore){this.restore=restore;}
            public void Dispose(){Action r=this.restore;this.restore=null;r?.Invoke();}
        }

        private static void Restore(string platform,int level,List<int> excluded,int previousDefault,RenderPipelineAsset previousAsset){
            foreach(int index in excluded){
                if(!QualitySettings.TryIncludePlatformAt(platform,index,out Exception error)){Debug.LogError(LogPrefix+"品質「"+QualitySettings.names[index]+"」を "+platform+" へ戻せません: "+error);}
            }
            SetLevelPipeline(level,previousAsset);
            SetPlatformDefaultQuality(platform,previousDefault);
            AssetDatabase.DeleteAsset(TemporaryFolder);
            AssetDatabase.SaveAssets();
        }

        // 検証器（OmniForwardRenderingPathValidator）は、ビルドに入る URP 資産の Renderer が Assets/Omni/Development・Experimental にあると拒否する。
        // ScaleComparisonPipeline の資産はそこにあるので、同じ設定の資産を一時の場所へ作ってビルドに使う（終了時に消す）。
        private const string TemporaryFolder="Assets/PrecisionBuildTemp";
        private static UniversalRenderPipelineAsset CreateBuildPipeline(){
            AssetDatabase.DeleteAsset(TemporaryFolder);
            AssetDatabase.CreateFolder("Assets","PrecisionBuildTemp");
            var renderer=ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(renderer,TemporaryFolder+"/PrecisionRenderer.asset");
            renderer.renderingMode=RenderingMode.ForwardPlus;renderer.depthPrimingMode=DepthPrimingMode.Disabled;renderer.copyDepthMode=CopyDepthMode.AfterOpaques;
            VirtualGeometryRendererSetup.EnsureFeature(renderer);
            EditorUtility.SetDirty(renderer);
            UniversalRenderPipelineAsset pipeline=UniversalRenderPipelineAsset.Create(renderer);
            AssetDatabase.CreateAsset(pipeline,TemporaryFolder+"/PrecisionPipeline.asset");
            pipeline.msaaSampleCount=1;pipeline.supportsHDR=false;pipeline.supportsCameraDepthTexture=true;pipeline.renderScale=1;
            EditorUtility.SetDirty(pipeline);
            AssetDatabase.SaveAssets();
            return pipeline;
        }

        // QualitySettings に品質ごとの URP 資産の setter が無いので、シリアライズ経由で書く。
        private static void SetLevelPipeline(int level,RenderPipelineAsset asset){
            var serialized=new SerializedObject(QualitySettings.GetQualitySettings());
            SerializedProperty levels=serialized.FindProperty("m_QualitySettings");
            if(levels==null||level<0||level>=levels.arraySize){throw new InvalidOperationException("品質 "+level+" の設定が見つかりません。");}
            SerializedProperty pipeline=levels.GetArrayElementAtIndex(level).FindPropertyRelative("customRenderPipeline");
            if(pipeline==null){throw new InvalidOperationException("品質に customRenderPipeline がありません。");}
            pipeline.objectReferenceValue=asset;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static int SetPlatformDefaultQuality(string platform,int level){
            UnityEngine.Object settings=QualitySettings.GetQualitySettings();
            if(settings==null){throw new InvalidOperationException("QualitySettings を読めません。");}
            var serialized=new SerializedObject(settings);
            SerializedProperty defaults=serialized.FindProperty("m_PerPlatformDefaultQuality");
            if(defaults==null||!defaults.isArray){throw new InvalidOperationException("QualitySettings に m_PerPlatformDefaultQuality がありません。");}
            for(int i=0;i<defaults.arraySize;i++){
                SerializedProperty element=defaults.GetArrayElementAtIndex(i);
                if(element.FindPropertyRelative("first")?.stringValue!=platform){continue;}
                SerializedProperty value=element.FindPropertyRelative("second");
                int previous=value.intValue;value.intValue=level;serialized.ApplyModifiedPropertiesWithoutUndo();
                return previous;
            }
            throw new InvalidOperationException(platform+" の既定の品質が見つかりません。");
        }

        private static long FolderBytes(string folder){
            long total=0;
            foreach(string path in Directory.GetFiles(folder,"*",SearchOption.AllDirectories)){
                if(path.EndsWith("build-report.json",StringComparison.Ordinal)||path.Contains("_BackUpThisFolder_ButDontShipItWithYourGame")){continue;}
                total+=new FileInfo(path).Length;
            }
            return total;
        }
    }
}
