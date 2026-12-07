using System;
using System.Collections.Generic;
using System.IO;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Earth2.Editor{
    /// <summary>
    /// Earth2.unity だけの Windows の Player を作る(速さの測定用。DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「測定と調整」)。
    /// 今の EarthToMoon の Player の作り(EarthToMoonPlayerBuilder)と同じく、ビルドの間だけ描画 API を D3D12 だけ・フレームの時間の統計を有効・
    /// 品質を PC High だけにし、Forward+ だけの組合せとシェーダーの絞り込み(OmniBuildShaderScope)を使う。スクリプトは Mono(この Editor に IL2CPP が無いため)。終わったら設定を戻す。
    /// 測り方: 出力の exe を <c>-screen-width 2560 -screen-height 1440 -screen-fullscreen 0 -earth2Measure &lt;出力の名前&gt;</c> で起動すると、
    /// 決まった飛行を記録して終わる(<see cref="Earth2FlightRecorder"/>)。
    /// </summary>
    public static class Earth2PlayerBuilder{
        public const string WindowsOutput="Build/Earth2/Windows/Earth2.exe";
        private const string QualityLevel="PC High";
        private const string LogPrefix="[Earth2 ビルド] ";

        public static string BuildWindows(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.StandaloneWindows64){
                throw new InvalidOperationException("ビルド対象が Windows ではありません(現在: "+EditorUserBuildSettings.activeBuildTarget+")。");
            }
            for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++){
                if(UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("保存していない Scene があるので始めません。");}
            }
            string[] scenes={Earth2SceneBuilder.ScenePath};
            bool automatic=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64);
            GraphicsDeviceType[] apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            bool frameTiming=PlayerSettings.enableFrameTimingStats;
            // この Editor には IL2CPP が入っていない(2026-11-22、ビルドが「IL2CPP is not installed」で失敗した)ので、ビルドの間だけ Mono にする。
            // Earth2 の重さは GPU が大半なので、速さの測定には Mono で足りる。
            var namedTarget=UnityEditor.Build.NamedBuildTarget.Standalone;
            ScriptingImplementation backend=PlayerSettings.GetScriptingBackend(namedTarget);
            try{
                PlayerSettings.SetScriptingBackend(namedTarget,ScriptingImplementation.Mono2x);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D12});
                PlayerSettings.enableFrameTimingStats=true;
                Action restoreQuality=RestrictQuality("Standalone",QualityLevel);
                try{
                    OmniRadialBuildPreparation.Prepare(scenes);
                    string folder=Path.GetDirectoryName(WindowsOutput);
                    if(Directory.Exists(folder)){Directory.Delete(folder,true);}
                    var request=new OmniBuildShaderRequest{Label="Earth2 ビルド",Target=BuildTarget.StandaloneWindows64,SkipTerrainDetailShadersWhenNoDetails=true,StripUnclassifiedHidden=true};
                    request.ScenePaths.Add(Earth2SceneBuilder.ScenePath);
                    // 実行時に名前で探すシェーダーの宣言は、Earth2 と地球の部品の分だけ残す
                    request.RuntimeLookupAssemblies=new HashSet<string>(StringComparer.Ordinal){"Omni.Earth2.Runtime","Omni.Earth.Runtime"};
                    BuildReport report;
                    using(OmniForwardPlusOnlyBuildScope.Begin(BuildTarget.StandaloneWindows64,scenes))
                    using(OmniBuildShaderScope.Begin(request)){
                        report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                            scenes=scenes,locationPathName=WindowsOutput,target=BuildTarget.StandaloneWindows64,targetGroup=BuildTargetGroup.Standalone,options=BuildOptions.None});
                    }
                    if(report.summary.result!=BuildResult.Succeeded){
                        throw new InvalidOperationException("ビルドに失敗しました: "+report.summary.result+" エラー "+report.summary.totalErrors+" 件");
                    }
                    return "built "+WindowsOutput+" ("+(report.summary.totalSize/1048576.0).ToString("F0")+" MB, "+report.summary.totalTime.TotalSeconds.ToString("F0")+" s)";
                }finally{
                    restoreQuality();
                }
            }finally{
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,automatic);
                if(!automatic){PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,apis);}
                PlayerSettings.enableFrameTimingStats=frameTiming;
                PlayerSettings.SetScriptingBackend(namedTarget,backend);
                AssetDatabase.SaveAssets();
            }
        }

        public const string WebGpuOutput="Build/Earth2/WebGPU";
        public const string WebGpuQualityLevel="Mobile High";

        /// <summary>隔離した複製プロジェクトの batchmode(-buildTarget WebGL)から呼ぶ(Tools/Build-Earth2WebPlayer.ps1)。</summary>
        public static void BuildWebGpuCommandLine(){
            try{Debug.Log(LogPrefix+BuildWebGpu());EditorApplication.Exit(0);}
            catch(Exception exception){Debug.LogError(LogPrefix+"WebGPU のビルドに失敗: "+exception);EditorApplication.Exit(1);}
        }

        /// <summary>WebGPU 単独の Player(Brotli、Forward+ の Mobile High だけ)。Web は WebGPU だけに対応する(Radial の制約)。</summary>
        public static string BuildWebGpu(){
            if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.WebGL){
                throw new InvalidOperationException("ビルド対象が WebGL ではありません(現在: "+EditorUserBuildSettings.activeBuildTarget+")。-buildTarget WebGL で起動してください。");
            }
            string[] scenes={Earth2SceneBuilder.ScenePath};
            bool automatic=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.WebGL);
            GraphicsDeviceType[] apis=PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL);
            WebGLCompressionFormat compression=PlayerSettings.WebGL.compressionFormat;
            bool fallback=PlayerSettings.WebGL.decompressionFallback;
            int maximumMemory=PlayerSettings.WebGL.maximumMemorySize;
            try{
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL,false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL,new[]{GraphicsDeviceType.WebGPU});
                PlayerSettings.WebGL.compressionFormat=WebGLCompressionFormat.Brotli;
                PlayerSettings.WebGL.decompressionFallback=true;
                PlayerSettings.WebGL.maximumMemorySize=4096;
                Action restoreQuality=RestrictQuality("WebGL",WebGpuQualityLevel);
                Action restoreSsao=DisableSsao(WebGpuQualityLevel);
                try{
                    OmniRadialBuildPreparation.Prepare(scenes);
                    string folder=WebGpuOutput;
                    if(Directory.Exists(folder)){Directory.Delete(folder,true);}
                    var request=new OmniBuildShaderRequest{Label="Earth2 WebGPU ビルド",Target=BuildTarget.WebGL,SkipTerrainDetailShadersWhenNoDetails=true,StripUnclassifiedHidden=true};
                    request.ScenePaths.Add(Earth2SceneBuilder.ScenePath);
                    request.RuntimeLookupAssemblies=new HashSet<string>(StringComparer.Ordinal){"Omni.Earth2.Runtime","Omni.Earth.Runtime"};
                    BuildReport report;
                    using(OmniForwardPlusOnlyBuildScope.Begin(BuildTarget.WebGL,scenes))
                    using(OmniBuildShaderScope.Begin(request)){
                        report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=scenes,locationPathName=folder,target=BuildTarget.WebGL,targetGroup=BuildTargetGroup.WebGL,options=BuildOptions.None});
                    }
                    if(report.summary.result!=BuildResult.Succeeded){
                        throw new InvalidOperationException("ビルドに失敗しました: "+report.summary.result+" エラー "+report.summary.totalErrors+" 件");
                    }
                    long total=0;foreach(string file in Directory.GetFiles(folder,"*",SearchOption.AllDirectories)){total+=new FileInfo(file).Length;}
                    return "built "+folder+" ("+(total/1048576.0).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+" MB, "+report.summary.totalTime.TotalSeconds.ToString("F0")+" s)";
                }finally{
                    restoreSsao();
                    restoreQuality();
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

        private const string SsaoFeatureTypeName="ScreenSpaceAmbientOcclusion";

        /// <summary>
        /// WebGPU 版の品質（Mobile High）の Renderer の SSAO を、ビルドの間だけ無効にして保存し、戻す Action を返す。
        /// Earth2 の地表・雲・空は自前のシェーダーで SSAO を読まない。Mobile High の SSAO は AfterOpaque（描画した色へそのまま掛ける）なので、Radial の圧縮した深度から作る
        /// 誤った遮蔽が画面全体の粒状ノイズになる（CosmicScale の WebGPU 版で確かめた: bb32ee6b）。既知の副作用: Player の起動で「Couldn't find the required resources for
        /// the ScreenSpaceAmbientOcclusion render feature」が数回出る（描画への影響なし）。
        /// </summary>
        private static Action DisableSsao(string levelName){
            int level=Array.IndexOf(QualitySettings.names,levelName);
            var asset=level<0?null:QualitySettings.GetRenderPipelineAssetAt(level) as UniversalRenderPipelineAsset;
            if(asset==null){throw new InvalidOperationException("品質「"+levelName+"」の URP の資産がありません。");}
            SerializedProperty list=new SerializedObject(asset).FindProperty("m_RendererDataList");
            var renderers=new List<ScriptableRendererData>();
            for(int i=0;i<list.arraySize;i++){
                var data=list.GetArrayElementAtIndex(i).objectReferenceValue as ScriptableRendererData;
                if(data!=null){renderers.Add(data);}
            }
            // 戻せない Renderer（資産でないもの）があれば、何も変えないうちに止める。
            var paths=new List<string>();
            foreach(ScriptableRendererData data in renderers){
                string path=AssetDatabase.GetAssetPath(data);
                if(string.IsNullOrEmpty(path)){throw new InvalidOperationException("Renderer「"+data.name+"」は資産でないので、SSAO を無効にすると戻せません。");}
                paths.Add(path);
            }
            var changed=new List<(string path,int index)>();
            for(int r=0;r<renderers.Count;r++){
                ScriptableRendererData data=renderers[r];
                for(int i=0;i<data.rendererFeatures.Count;i++){
                    ScriptableRendererFeature feature=data.rendererFeatures[i];
                    if(feature==null||!feature.isActive||feature.GetType().Name!=SsaoFeatureTypeName){continue;}
                    feature.SetActive(false);
                    EditorUtility.SetDirty(feature);EditorUtility.SetDirty(data);
                    changed.Add((paths[r],i));
                }
            }
            AssetDatabase.SaveAssets();
            return ()=>RestoreSsao(changed);
        }

        /// <summary>覚えた SSAO を全部有効へ戻してから、戻せなかったものをまとめて投げる。</summary>
        private static void RestoreSsao(List<(string path,int index)> changed){
            var missing=new List<string>();
            foreach((string path,int index) in changed){
                var data=AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(path);
                ScriptableRendererFeature feature=data!=null&&index<data.rendererFeatures.Count?data.rendererFeatures[index]:null;
                if(feature==null||feature.GetType().Name!=SsaoFeatureTypeName){missing.Add(path+" の "+index+" 番目");continue;}
                feature.SetActive(true);
                EditorUtility.SetDirty(feature);EditorUtility.SetDirty(data);
            }
            AssetDatabase.SaveAssets();
            if(missing.Count>0){
                string message="SSAO を有効へ戻せません（読めない feature: "+string.Join(", ",missing)+"）。";
                Debug.LogError(LogPrefix+message);
                throw new InvalidOperationException(message);
            }
        }

        // 品質をビルドの間だけ 1 段にする(今の EarthToMoonPlayerBuilder.RestrictQuality と同じ作り)。戻す処理を返す。
        private static Action RestrictQuality(string platform,string levelName){
            int level=Array.IndexOf(QualitySettings.names,levelName);
            if(level<0){throw new InvalidOperationException("品質「"+levelName+"」がありません。");}
            int[] active=QualitySettings.GetActiveQualityLevelsForPlatform(platform);
            int previousDefault=SetPlatformDefaultQuality(platform,level);
            var excluded=new List<int>();
            try{
                foreach(int index in active){
                    if(index==level){continue;}
                    if(!QualitySettings.TryExcludePlatformAt(platform,index,out Exception error)){throw new InvalidOperationException("品質「"+QualitySettings.names[index]+"」を外せません: "+error);}
                    excluded.Add(index);
                }
            }catch{
                Restore(platform,excluded,previousDefault);
                throw;
            }
            return ()=>Restore(platform,excluded,previousDefault);
        }

        private static void Restore(string platform,List<int> excluded,int previousDefault){
            foreach(int index in excluded){
                if(!QualitySettings.TryIncludePlatformAt(platform,index,out Exception error)){Debug.LogError(LogPrefix+"品質「"+QualitySettings.names[index]+"」を戻せません: "+error);}
            }
            SetPlatformDefaultQuality(platform,previousDefault);
            AssetDatabase.SaveAssets();
        }

        private static int SetPlatformDefaultQuality(string platform,int level){
            var settings=AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if(settings.Length==0){throw new InvalidOperationException("QualitySettings を読めません。");}
            // 先頭の物とは限らない(読み込みの順が変わる)ので、この項目を持つ物を探す。
            SerializedObject serialized=null;SerializedProperty defaults=null;
            foreach(UnityEngine.Object candidate in settings){
                var trial=new SerializedObject(candidate);
                SerializedProperty found=trial.FindProperty("m_PerPlatformDefaultQuality");
                if(found!=null){serialized=trial;defaults=found;break;}
            }
            if(defaults==null){throw new InvalidOperationException("QualitySettings に既定の品質の項目がありません("+settings.Length+" 個を調べた)。");}
            for(int i=0;i<defaults.arraySize;i++){
                SerializedProperty element=defaults.GetArrayElementAtIndex(i);
                if(element.FindPropertyRelative("first").stringValue!=platform){continue;}
                SerializedProperty value=element.FindPropertyRelative("second");
                int previous=value.intValue;
                value.intValue=level;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                return previous;
            }
            throw new InvalidOperationException(platform+" の既定の品質が見つかりません。");
        }
    }
}
