using System;
using System.Collections.Generic;
using System.IO;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Earth2.Editor{
    /// <summary>
    /// Earth2.unity だけの Windows の Player を作る(速さの測定用。Docs/Plans/0.2.0/Earth2Design.md の「測定と調整」)。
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
