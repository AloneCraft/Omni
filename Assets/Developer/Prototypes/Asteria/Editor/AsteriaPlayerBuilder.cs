using System;
using System.IO;
using System.Reflection;
using Omni.Editor.BatchRendering;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// Asteria の Windows Player のビルド（受入用）。コマンドライン（-quit は付けない。準備の完了を Editor の更新で待つため）:
    /// -executeMethod Omni.Asteria.Editor.AsteriaPlayerBuilder.BuildWindows -asteriaBuildPath &lt;出力フォルダ&gt;。
    /// Omni Manager のビルドと同じ準備を順に行う: Build Settings を Asteria.unity だけにする → 対数版の標準 URP Shader の生成と保証
    /// （OmniRadialBuildPreparation.Prepare）→ SSAO の resource の接続（OmniSsaoResourceAdapter.TryInstall。internal なのでリフレクション）→
    /// Scene BRG の sidecar の全体生成（RequestBuildScenesGeneration の完了待ち）→ Development ビルド。
    /// Build Settings と PlayerSettings などを書き換えるので、終了後に git で確認して戻す。成功なら終了コード 0、失敗は 1。
    /// </summary>
    public static class AsteriaPlayerBuilder{
        private const double SidecarTimeoutSeconds=900;
        private const string ActiveKey="AsteriaPlayerBuilder.Active",OutputKey="AsteriaPlayerBuilder.Output",SequenceKey="AsteriaPlayerBuilder.Sequence";
        private const int MaximumAttempts=6;
        private static string s_Output;
        private static double s_Started;
        private static int s_ReportSequenceBefore,s_Attempts;

        /// <summary>ドメインの再読み込みのあとも続ける（BuildPlayer は再読み込みの予約が残っていると失敗するので、再読み込みを挟んで待ち直す）。</summary>
        [InitializeOnLoadMethod]
        private static void Resume(){
            if(!SessionState.GetBool(ActiveKey,false)){return;}
            s_Output=SessionState.GetString(OutputKey,null);
            s_ReportSequenceBefore=SessionState.GetInt(SequenceKey,0);
            s_Started=EditorApplication.timeSinceStartup;
            EditorApplication.update-=WaitForSidecars;
            EditorApplication.update+=WaitForSidecars;
        }

        public static void BuildWindows(){
            s_Output=Argument("-asteriaBuildPath");
            if(string.IsNullOrEmpty(s_Output)){throw new ArgumentException("-asteriaBuildPath <出力フォルダ> が必要です。");}
            Directory.CreateDirectory(s_Output);
            string[] scenes={AsteriaSceneBuilder.ScenePath};
            EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(scenes[0],true)};
            Omni.Editor.Build.OmniRadialBuildPreparation.Prepare(scenes);
            ConnectSsao();
            s_ReportSequenceBefore=RadialSceneBrgEditorIntegration.LastBuildScenesReport?.Sequence??0;
            SessionState.SetBool(ActiveKey,true);SessionState.SetString(OutputKey,s_Output);SessionState.SetInt(SequenceKey,s_ReportSequenceBefore);
            if(!RadialSceneBrgEditorIntegration.RequestBuildScenesGeneration()){Debug.LogWarning("[AsteriaPlayerBuilder] Scene BRG の全体生成は予約済みか実行中です。完了を待ちます。");}
            s_Started=EditorApplication.timeSinceStartup;
            EditorApplication.update+=WaitForSidecars;
        }

        /// <summary>SSAO の共有 resource（Omni 生成物）を GlobalSettings へ接続する。Windows と WebGPU のビルダーが、Prepare の前に呼ぶ（複製プロジェクトでは未接続から始まる）。</summary>
        internal static void ConnectSsao(){
            Type adapter=Type.GetType("Omni.Editor.Build.OmniSsaoResourceAdapter, Omni.Editor");
            MethodInfo install=adapter?.GetMethod("TryInstall",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
            if(install==null){Debug.LogWarning("[AsteriaPlayerBuilder] OmniSsaoResourceAdapter.TryInstall が見つかりません。");return;}
            var args=new object[]{null};
            bool ok=(bool)install.Invoke(null,args);
            Debug.Log($"[AsteriaPlayerBuilder] SSAO install ok={ok} {args[0]}");
            AssetDatabase.SaveAssets();
        }

        private static void WaitForSidecars(){
            if(EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            RadialSceneBrgPreparationReport report=RadialSceneBrgEditorIntegration.LastBuildScenesReport;
            // 再読み込みのあとは報告が空に戻るので、再読み込みを越えた場合は完了済みとみなす（SessionState の印は全体生成の後に立てる）
            bool done=(report!=null&&report.Sequence>s_ReportSequenceBefore)||SessionState.GetBool(ActiveKey+".Generated",false);
            if(done){SessionState.SetBool(ActiveKey+".Generated",true);}
            if(!done&&EditorApplication.timeSinceStartup-s_Started<SidecarTimeoutSeconds){return;}
            EditorApplication.update-=WaitForSidecars;
            if(!done){Debug.LogError("[AsteriaPlayerBuilder] Scene BRG の全体生成が時間内に終わりませんでした。");EditorApplication.Exit(1);return;}
            if(report!=null){
                Debug.Log($"[AsteriaPlayerBuilder] Scene BRG sidecars: updated={report.UpdatedSidecars} failure={(report.Failure!=null?report.Failure.ToString():"none")}");
                if(report.Failure!=null){EditorApplication.Exit(1);return;}
            }
            AssetDatabase.Refresh();
            if(EditorApplication.isCompiling||EditorApplication.isUpdating){EditorApplication.update+=WaitForSidecars;return;}
            try{
                var options=new BuildPlayerOptions{
                    scenes=new[]{AsteriaSceneBuilder.ScenePath},
                    locationPathName=Path.Combine(s_Output,"Asteria.exe"),
                    target=BuildTarget.StandaloneWindows64,
                    options=BuildOptions.Development,
                };
                // BuildPlayer の直前にもう一度。読み込み済みの SSAO の Renderer feature の cache は描画の直前にしか揃わないので、batchmode ではここで揃える
                Omni.Editor.Build.OmniRadialBuildPreparation.Prepare(options.scenes);
                BuildSummary summary;
                // -asteriaContent: 声などを Addressables のバンドルへ出し、出力の隣の Content/ へ写す（無ければ従来どおり）
                using(AsteriaContent.Begin(s_Output)){summary=BuildPipeline.BuildPlayer(options).summary;}
                if(summary.result==BuildResult.Unknown&&++s_Attempts<MaximumAttempts){
                    // 「ドメインの再読み込みが予約されている」などで始まらなかった。少し待って、もう一度試す。
                    Debug.LogWarning($"[AsteriaPlayerBuilder] BuildPlayer が始まりませんでした（{s_Attempts}/{MaximumAttempts}）。待って再試行します。");
                    s_Started=EditorApplication.timeSinceStartup;
                    EditorApplication.update+=RetryLater;
                    return;
                }
                Debug.Log($"[AsteriaPlayerBuilder] result={summary.result} errors={summary.totalErrors} warnings={summary.totalWarnings} size={summary.totalSize} time={summary.totalTime}");
                EditorApplication.Exit(summary.result==BuildResult.Succeeded?0:1);
            }catch(Exception e){
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        private static void RetryLater(){
            if(EditorApplication.timeSinceStartup-s_Started<5){return;}
            EditorApplication.update-=RetryLater;
            EditorApplication.update+=WaitForSidecars;
        }

        private static string Argument(string name){
            string[] args=Environment.GetCommandLineArgs();
            int at=Array.IndexOf(args,name);
            return at>=0&&at+1<args.Length?args[at+1]:null;
        }
    }
}
