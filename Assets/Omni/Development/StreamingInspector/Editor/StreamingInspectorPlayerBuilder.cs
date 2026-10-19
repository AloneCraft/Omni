using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.StreamingInspector.Editor{
    /// <summary>
    /// 試験台(StreamingInspector.unity)の WebGPU(単独)Player を作る。<c>Omni.Moon.Editor.MoonPlayerBuilder</c> と同じ手順(デモと試験台はコードを共有しないので複製):
    /// ビルドの間だけ描画 API と品質を 1 つにして戻す、使わないシェーダーの間引き、SSAO を含まない Renderer の URP 資産への一時の差し替え
    /// (Mobile High の SSAO は AfterOpaque で、圧縮した深度から粒状のノイズを作る)。
    /// 合成 pack(.otp、約 9.6 MB ×2)は Player に入れない: 実ファイルの取得元(<c>?inspector-source=real</c>)はページの隣の StreamingAssets/StreamingInspector/ から
    /// HTTP Range で読むので、Tools/Build-StreamingInspectorPlayer.ps1 がビルド後に出力の隣へ置く。pack が出力に入っていたら失敗にする。
    /// 隔離した複製プロジェクトの batchmode から呼ぶ。出力は Build/StreamingInspector/WebGPU、内訳は build-report.json。
    /// </summary>
    public static class StreamingInspectorPlayerBuilder{
        private const string LogPrefix="[試験台のビルド] ";
        public const string WebGpuOutput="Build/StreamingInspector/WebGPU";
        public const long WebGpuSizeLimitBytes=100L*1024*1024;
        public const string WebGpuQualityLevel="Mobile High";
        private const string TemporaryFolder="Assets/StreamingInspectorBuildTemp";
        private static readonly string[] ScenePaths={StreamingInspectorSceneBuilder.ScenePath};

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
                PlayerSettings.WebGL.compressionFormat=WebGLCompressionFormat.Brotli;
                PlayerSettings.WebGL.decompressionFallback=true;
                PlayerSettings.WebGL.maximumMemorySize=2048;
                using(UseBuildPipeline("WebGL",WebGpuQualityLevel)){
                    return Build(WebGpuOutput,BuildTarget.WebGL,BuildTargetGroup.WebGL,WebGpuSizeLimitBytes);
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

        private static string Build(string folder,BuildTarget target,BuildTargetGroup group,long sizeLimit){
            for(int i=0;i<SceneManager.sceneCount;i++){
                if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存の Scene があります: "+SceneManager.GetSceneAt(i).path);}
            }
            if(!File.Exists(StreamingInspectorSceneBuilder.ScenePath)){throw new FileNotFoundException("試験台の Scene がありません: "+StreamingInspectorSceneBuilder.ScenePath);}
            if(Directory.Exists(folder)){Directory.Delete(folder,true);}
            Debug.Log(LogPrefix+target+" のビルドを始めます。出力="+folder);
            var request=new OmniBuildShaderRequest{Label="試験台のビルド",Target=target,SkipTerrainDetailShadersWhenNoDetails=true,StripUnclassifiedHidden=true};
            foreach(string scene in ScenePaths){request.ScenePaths.Add(scene);}
            BuildReport report;
            using(OmniBuildShaderScope.Begin(request)){
                report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=ScenePaths,locationPathName=folder,target=target,targetGroup=group,options=BuildOptions.None});
            }
            if(report.summary.result!=BuildResult.Succeeded){
                throw new InvalidOperationException(target+" のビルドに失敗しました: "+report.summary.result+" エラー "+report.summary.totalErrors+" 件");
            }
            string[] packs=Directory.GetFiles(folder,"*.otp",SearchOption.AllDirectories);
            if(packs.Length>0){throw new InvalidOperationException("出力に pack(.otp)が入っています(Player に入れない約束): "+packs[0]+" ほか "+(packs.Length-1)+" 件。複製プロジェクトへ Assets/StreamingAssets を写していませんか。");}
            long total=FolderBytes(folder);
            File.WriteAllText(Path.Combine(folder,"build-report.json"),"{\n  \"target\": \""+target+"\",\n  \"outputBytes\": "+total+",\n  \"limitBytes\": "+sizeLimit+"\n}\n",new UTF8Encoding(false));
            string result=target+" のビルドに成功しました。出力の合計="+(total/1048576.0).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+"MB";
            if(sizeLimit>0&&total>=sizeLimit){throw new InvalidOperationException(result+"。上限("+sizeLimit/1048576+"MB)を超えています。");}
            return result;
        }

        /// <summary>
        /// ビルドの間だけ、品質を <paramref name="levelName"/> の 1 つにし、その URP 資産を SSAO の無い Renderer の資産へ差し替える。
        /// Dispose で、品質の一覧・既定・URP 資産を元へ戻して保存する。
        /// </summary>
        private static IDisposable UseBuildPipeline(string platform,string levelName){
            int level=Array.IndexOf(QualitySettings.names,levelName);
            if(level<0){throw new InvalidOperationException("品質「"+levelName+"」がありません。");}
            UniversalRenderPipelineAsset pipeline=CreateBuildPipeline();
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

        // 検証器(OmniForwardRenderingPathValidator)は、ビルドに入る URP 資産の Renderer が Assets/Omni/Development・Experimental にあると拒否する。
        // 一時の場所へ作ってビルドに使う(終了時に消す)。Renderer は新規なので SSAO の feature は入らない。
        private static UniversalRenderPipelineAsset CreateBuildPipeline(){
            AssetDatabase.DeleteAsset(TemporaryFolder);
            AssetDatabase.CreateFolder("Assets","StreamingInspectorBuildTemp");
            var renderer=ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(renderer,TemporaryFolder+"/InspectorRenderer.asset");
            renderer.renderingMode=RenderingMode.ForwardPlus;renderer.depthPrimingMode=DepthPrimingMode.Disabled;renderer.copyDepthMode=CopyDepthMode.AfterOpaques;
            foreach(ScriptableRendererFeature feature in renderer.rendererFeatures){
                if(feature!=null&&feature.GetType().Name=="ScreenSpaceAmbientOcclusion"){throw new InvalidOperationException("ビルド用の Renderer に SSAO が入っています。");}
            }
            EditorUtility.SetDirty(renderer);
            UniversalRenderPipelineAsset pipeline=UniversalRenderPipelineAsset.Create(renderer);
            AssetDatabase.CreateAsset(pipeline,TemporaryFolder+"/InspectorPipeline.asset");
            pipeline.msaaSampleCount=1;pipeline.supportsHDR=false;pipeline.supportsCameraDepthTexture=false;pipeline.renderScale=1;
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
