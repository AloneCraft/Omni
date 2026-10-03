using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// Asteria 専用のファイル要求ブリッジ。Temp/Asteria/request.txt を読み、response.txt へ結果を書きます（Tools/Invoke-Asteria.ps1）。
    /// 他のデモのブリッジ（Temp/CosmicScale など）とは別のファイルを使い、要求を奪い合いません。
    /// コマンド: status | refresh | test
    /// （Scene の生成・Play・撮影のコマンドは、Asteria.unity を作る段階で足します。）
    /// </summary>
    [InitializeOnLoad]
    public static class AsteriaAutomation{
        private const string Request="Temp/Asteria/request.txt";
        private const string Response="Temp/Asteria/response.txt";
        /// <summary>テスト結果などを置くフォルダー（プロジェクトの Logs の下、git の対象外）。</summary>
        public const string LogFolder="Logs/Asteria";
        private static double s_Next;
        private static readonly string[] RelatedTests={
            "Omni.Editor.Tests.OmniProductSceneLayoutTests",
        };

        static AsteriaAutomation(){EditorApplication.update+=Poll;}

        private static void Poll(){
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(!File.Exists(Request)){return;}
            string text=File.ReadAllText(Request).Trim();
            File.Delete(Request);
            try{
                if(text=="test"){RunTests();return;}
                Write("OK\n"+Execute(text));
            }catch(Exception e){
                Write("ERROR\n"+e);
                Debug.LogException(e);
            }
        }

        private static void Write(string body){
            Directory.CreateDirectory(Path.GetDirectoryName(Response));
            File.WriteAllText(Response,body);
        }

        internal static string Execute(string text){
            if(text=="status"){return Status();}
            if(text=="refresh"){
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                return "refreshed; compiling="+EditorApplication.isCompiling;
            }
            throw new ArgumentException("未知のコマンド: "+text);
        }

        private static string Status(){
            var b=new StringBuilder();
            b.AppendLine("project="+Path.GetFullPath("."));
            b.AppendLine("playing="+EditorApplication.isPlaying+" compiling="+EditorApplication.isCompiling);
            b.AppendLine("time="+DateTime.Now.ToString("HH:mm:ss",CultureInfo.InvariantCulture));
            return b.ToString();
        }

        private static void RunTests(){
            var api=ScriptableObject.CreateInstance<TestRunnerApi>();
            var callbacks=new TestCallbacks(api);
            api.RegisterCallbacks(callbacks);
            api.Execute(new ExecutionSettings(
                new Filter{testMode=TestMode.EditMode,assemblyNames=new[]{"Omni.Asteria.Tests"}},
                new Filter{testMode=TestMode.EditMode,groupNames=RelatedTests}));
        }

        private sealed class TestCallbacks:ICallbacks{
            private readonly TestRunnerApi m_Api;
            public TestCallbacks(TestRunnerApi api){this.m_Api=api;}
            public void RunStarted(ITestAdaptor testsToRun){}
            public void RunFinished(ITestResultAdaptor result){
                var failures=new StringBuilder();
                var names=new StringBuilder();
                Collect(result,failures,names);
                string summary=FormattableString.Invariant($"passed={result.PassCount}; failed={result.FailCount}; skipped={result.SkipCount}; inconclusive={result.InconclusiveCount}; duration={result.Duration:F1}s");
                string status=result.FailCount>0||result.PassCount==0?"ERROR":"OK";
                Directory.CreateDirectory(LogFolder+"/Tests");
                string body=status+"\n"+summary+"\n"+failures+"\nexecuted:\n"+names;
                File.WriteAllText(LogFolder+"/Tests/last.txt",body);
                TestRunnerApi.SaveResultToFile(result,Path.GetFullPath(LogFolder+"/Tests/last.xml"));
                Write(body);
                this.m_Api.UnregisterCallbacks(this);
                UnityEngine.Object.DestroyImmediate(this.m_Api);
            }
            public void TestStarted(ITestAdaptor test){}
            public void TestFinished(ITestResultAdaptor result){}
            private static void Collect(ITestResultAdaptor result,StringBuilder failures,StringBuilder names){
                if(!result.HasChildren){
                    names.AppendLine(result.TestStatus+" "+result.FullName);
                    if(result.TestStatus==TestStatus.Failed){failures.AppendLine("FAIL "+result.FullName+"\n  "+result.Message);}
                    return;
                }
                foreach(ITestResultAdaptor child in result.Children){Collect(child,failures,names);}
            }
        }
    }
}
