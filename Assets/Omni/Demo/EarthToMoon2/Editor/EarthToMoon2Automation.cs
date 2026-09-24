using System;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.EarthToMoon2.Editor{
    /// <summary>
    /// EarthToMoon2専用のファイル要求ブリッジ。Temp/EarthToMoon2/request.txtを読み、response.txtへ結果を書きます。
    /// Tools/Invoke-EarthToMoon2.ps1から使います。EarthToMoonAutomationとは別のファイルを使い、要求を奪い合いません。
    /// コマンド: build | status | validate | test | open | capture:&lt;秒&gt;:&lt;名前&gt; | play | stop | seek:&lt;秒&gt;
    /// </summary>
    [InitializeOnLoad]
    public static class EarthToMoon2Automation{
        private const string Request="Temp/EarthToMoon2/request.txt";
        private const string Response="Temp/EarthToMoon2/response.txt";
        private const string CaptureFolder="Logs/EarthToMoon2/Captures";
        private static double s_Next;

        static EarthToMoon2Automation(){EditorApplication.update+=Poll;}

        private static PendingCapture s_Pending;
        /// <summary>Play中の撮影要求。シーク後に表面LODが細分化されるまで実時間で待ってから描画します。</summary>
        private sealed class PendingCapture{
            public double Seconds;
            public string Label;
            public double RenderAt;
            public double Deadline;
        }

        private static void Poll(){
            if(s_Pending!=null){PollPendingCapture();return;}
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(!File.Exists(Request)){return;}
            string text=File.ReadAllText(Request).Trim();File.Delete(Request);
            try{
                if(text=="test"){RunTests();return;}
                if(text.StartsWith("capture:",StringComparison.Ordinal)&&EditorApplication.isPlaying){BeginPlayCapture(text);return;}
                string result=Execute(text);
                File.WriteAllText(Response,"OK\n"+result);
            }catch(Exception e){
                File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);
            }
        }

        /// <summary>1件の要求を実行し、応答本文を返します。</summary>
        internal static string Execute(string text){
            if(text=="build"){return EarthToMoon2SceneBuilder.Build();}
            if(text=="validate"){return EarthToMoon2Validation.Run();}
            if(text=="status"){return Status();}
            if(text=="play"){OpenSceneSingle();EditorApplication.isPlaying=true;return "entering play";}
            if(text=="open"){OpenSceneSingle();return "opened "+EarthToMoon2SceneBuilder.ScenePath;}
            if(text.StartsWith("atm-debug:",StringComparison.Ordinal)){
                float mode=float.Parse(text.Substring(10),CultureInfo.InvariantCulture);
                Shader.SetGlobalFloat("_AtmDebug",mode);return "atm-debug="+mode.ToString(CultureInfo.InvariantCulture);
            }
            if(text=="stop"){EditorApplication.isPlaying=false;return "exiting play";}
            if(text.StartsWith("seek:",StringComparison.Ordinal)){
                double seconds=double.Parse(text.Substring(5),CultureInfo.InvariantCulture);
                FindDirector().Seek(seconds);return "time="+seconds.ToString("R",CultureInfo.InvariantCulture);
            }
            if(text.StartsWith("capture:",StringComparison.Ordinal)){return Capture(text);}
            throw new ArgumentException("Unknown EarthToMoon2 command: "+text);
        }

        /// <summary>EarthToMoon2の実行時に確認する既存テスト(完全修飾名)。Scene許可リスト化した契約テストです。</summary>
        private static readonly string[] RelatedTests={"Omni.Editor.Tests.OmniProductSceneLayoutTests.ProductDemoScenesAreAllowListedAndStandardShadersStayInVerification"};

        /// <summary>
        /// Omni.EarthToMoon2.Testsの全テストと関連する既存契約テストだけをEditModeで実行し、完了時にresponse.txtへ件数と失敗を書きます。
        /// 既存のOmniOpenEditorAutomationを変更せずに、EarthToMoon2の回帰だけを短時間で確認するための入口です。
        /// </summary>
        private static void RunTests(){
            var api=ScriptableObject.CreateInstance<TestRunnerApi>();
            var callbacks=new TestCallbacks(api);
            api.RegisterCallbacks(callbacks);
            api.Execute(new ExecutionSettings(
                new Filter{testMode=TestMode.EditMode,assemblyNames=new[]{"Omni.EarthToMoon2.Tests"}},
                new Filter{testMode=TestMode.EditMode,testNames=RelatedTests}));
        }

        /// <summary>TestRunnerApiの結果を集計し、失敗テストの名前とメッセージを応答へ書きます。</summary>
        private sealed class TestCallbacks:ICallbacks{
            private readonly TestRunnerApi m_Api;
            public TestCallbacks(TestRunnerApi api){this.m_Api=api;}
            public void RunStarted(ITestAdaptor testsToRun){}
            public void RunFinished(ITestResultAdaptor result){
                var failures=new System.Text.StringBuilder();
                Collect(result,failures);
                string summary=FormattableString.Invariant($"passed={result.PassCount}; failed={result.FailCount}; skipped={result.SkipCount}; inconclusive={result.InconclusiveCount}; duration={result.Duration:0.00}s");
                string status="OK";if(result.FailCount>0||result.PassCount==0){status="ERROR";}
                Directory.CreateDirectory("Logs/EarthToMoon2/Tests");
                string body=status+"\n"+summary+"\n"+failures;
                File.WriteAllText("Logs/EarthToMoon2/Tests/last.txt",body);
                File.WriteAllText(Response,body);
                this.m_Api.UnregisterCallbacks(this);
                UnityEngine.Object.DestroyImmediate(this.m_Api);
            }
            public void TestStarted(ITestAdaptor test){}
            public void TestFinished(ITestResultAdaptor result){}
            private static void Collect(ITestResultAdaptor result,System.Text.StringBuilder failures){
                if(!result.HasChildren){
                    if(result.TestStatus==TestStatus.Failed){failures.AppendLine("FAIL "+result.FullName+"\n  "+result.Message);}
                    return;
                }
                foreach(var child in result.Children){Collect(child,failures);}
            }
        }

        /// <summary>Play中はそのSceneの、Edit中は一時的に開いたSceneのDemo Directorを返します。</summary>
        private static EarthToMoon2Director FindDirector(){
            Scene scene=SceneManager.GetSceneByPath(EarthToMoon2SceneBuilder.ScenePath);
            if(!scene.IsValid()||!scene.isLoaded){throw new InvalidOperationException("EarthToMoon2.unityが開かれていません。");}
            foreach(GameObject root in scene.GetRootGameObjects()){
                var director=root.GetComponent<EarthToMoon2Director>();
                if(director!=null){return director;}
            }
            throw new InvalidOperationException("Demo Directorがありません。");
        }

        /// <summary>
        /// EarthToMoon2だけを開きます。共有Editorで保存ダイアログを出して止めないよう、未保存のSceneがあれば開かずに中止します。
        /// </summary>
        private static void OpenSceneSingle(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("既にPlay中です。");}
            Scene active=SceneManager.GetActiveScene();
            if(active.path==EarthToMoon2SceneBuilder.ScenePath&&SceneManager.sceneCount==1){return;}
            var dirty=new System.Collections.Generic.List<string>();
            for(int i=0;i<SceneManager.sceneCount;i++){
                Scene scene=SceneManager.GetSceneAt(i);
                if(scene.isDirty){
                    string name=scene.path;if(string.IsNullOrEmpty(name)){name="(untitled)";}
                    dirty.Add(name);
                }
            }
            if(dirty.Count>0){throw new InvalidOperationException("未保存のSceneがあるためEarthToMoon2を開きません: "+string.Join(", ",dirty));}
            EditorSceneManager.OpenScene(EarthToMoon2SceneBuilder.ScenePath,OpenSceneMode.Single);
        }

        private static string Status(){
            Scene scene=SceneManager.GetSceneByPath(EarthToMoon2SceneBuilder.ScenePath);
            string state="Scene loaded="+(scene.IsValid()&&scene.isLoaded)+"\nPlayMode="+EditorApplication.isPlaying;
            var loaded=new System.Collections.Generic.List<string>();
            for(int i=0;i<SceneManager.sceneCount;i++){loaded.Add(SceneManager.GetSceneAt(i).path);}
            state+="\nLoadedScenes="+string.Join(", ",loaded);
            if(scene.IsValid()&&scene.isLoaded){
                var d=FindDirector();
                state+="\nTime="+d.TimeSeconds.ToString("R",CultureInfo.InvariantCulture)+"\nFree="+d.Free+"\nEarthAltitude="+d.EarthAltitude.ToString("R",CultureInfo.InvariantCulture)+
                    "\nMoonAltitude="+d.Altitude.ToString("R",CultureInfo.InvariantCulture)+"\nBake="+d.GetComponent<L.BakePlaybackController>().FirstRejection;
                if(d.MoonSurface!=null){var lod=d.MoonSurface.Diagnostics;state+="\nMoonLod leaves="+lod.LeafCount+" level="+lod.DeepestLevel+"/"+lod.DesiredLevel;}
                var earth=UnityEngine.Object.FindAnyObjectByType<EarthToMoon2EarthSurface>();
                if(earth!=null){var lod=earth.Diagnostics;state+="\nEarthLod leaves="+lod.LeafCount+" level="+lod.DeepestLevel+"/"+lod.DesiredLevel+" renderers="+lod.RendererCount;}
                state+="\nBRG="+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState;
                state+="\nAtmosphere enqueued="+EarthToMoon2Atmosphere.EnqueuedCount+" recorded="+EarthToMoon2Atmosphere.RecordedCount+" cameraKm="+EarthToMoon2Atmosphere.LastCameraKm.ToString("F3")+" toSun="+EarthToMoon2Atmosphere.LastToSun.ToString("F3");
            }
            return state;
        }

        private static void ParseCapture(string text,out double seconds,out string label){
            string[] parts=text.Split(':');
            if(parts.Length!=3){throw new ArgumentException("capture:<秒>:<名前>");}
            seconds=double.Parse(parts[1],CultureInfo.InvariantCulture);
            label=parts[2];
            foreach(char c in label){if(!char.IsLetterOrDigit(c)&&c!='-'&&c!='_'){throw new ArgumentException("名前は英数字・-・_のみです。");}}
        }

        /// <summary>Main Cameraを1920x1080のRenderTextureへ描画し、Logs/EarthToMoon2/Capturesへ保存します。UI Toolkitの画面HUDは含みません。</summary>
        private static string RenderToPng(Camera camera,string label,out RenderTexture target,out Texture2D image){
            target=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32){name="EarthToMoon2Capture"};
            RenderTexture previousTarget=camera.targetTexture;
            camera.targetTexture=target;
            // 読み込まれている全Sceneが写ります(Camera.sceneはRadial/BRG描画に効きません)。検証撮影はopenで単独にしてから行います。
            try{camera.Render();}finally{camera.targetTexture=previousTarget;}
            RenderTexture active=RenderTexture.active;RenderTexture.active=target;
            image=new Texture2D(1920,1080,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1920,1080),0,0);image.Apply();
            RenderTexture.active=active;
            Directory.CreateDirectory(CaptureFolder);
            string path=Path.GetFullPath(CaptureFolder+"/"+label+".png");
            File.WriteAllBytes(path,image.EncodeToPNG());
            return path;
        }

        /// <summary>Play中の撮影を開始します。指定時刻へシークして一時停止し、4秒後(表面LODの細分化待ち)に描画します。</summary>
        private static void BeginPlayCapture(string text){
            ParseCapture(text,out double seconds,out string label);
            FindDirector().Seek(seconds);
            double now=EditorApplication.timeSinceStartup;
            s_Pending=new PendingCapture{Seconds=seconds,Label=label,RenderAt=now+4,Deadline=now+60};
        }

        private static void PollPendingCapture(){
            PendingCapture pending=s_Pending;
            try{
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("撮影待ちの間にPlayが終了しました。");}
                if(EditorApplication.timeSinceStartup<pending.RenderAt){return;}
                s_Pending=null;
                var director=FindDirector();
                string path=RenderToPng(director.RenderCamera,pending.Label,out RenderTexture target,out Texture2D image);
                UnityEngine.Object.DestroyImmediate(image);target.Release();UnityEngine.Object.DestroyImmediate(target);
                File.WriteAllText(Response,"OK\ncapture="+path+"\ntime="+pending.Seconds.ToString("R",CultureInfo.InvariantCulture)+"\nplay=True\n"+Status());
            }catch(Exception e){
                s_Pending=null;
                File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);
            }
        }

        /// <summary>
        /// capture:&lt;秒&gt;:&lt;名前&gt;。指定時刻へSeekしたMain Cameraを1920x1080でRenderTextureへ描画しPNG保存します。
        /// Edit中は一時的にSceneを追加で開き、撮影後に保存せず閉じます(Seekで動いたLogical値を保存しないため)。
        /// Edit Modeでは月面LODなどPlay開始時に初期化する要素は描画されません。受入画像はPlay中に撮影します。
        /// </summary>
        private static string Capture(string text){
            ParseCapture(text,out double seconds,out string label);
            Scene previous=SceneManager.GetActiveScene();
            Scene scene=SceneManager.GetSceneByPath(EarthToMoon2SceneBuilder.ScenePath);
            bool opened=false;
            if(!scene.IsValid()||!scene.isLoaded){
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Play中はEarthToMoon2を開いてから撮影してください。");}
                scene=EditorSceneManager.OpenScene(EarthToMoon2SceneBuilder.ScenePath,OpenSceneMode.Additive);opened=true;
            }
            RenderTexture target=null;Texture2D image=null;
            try{
                // RenderSettings(skybox・環境光・フォグ)はアクティブSceneのものが使われるため、撮影中だけEarthToMoon2をアクティブにします。
                SceneManager.SetActiveScene(scene);
                var director=FindDirector();
                director.Seek(seconds);
                string path=RenderToPng(director.RenderCamera,label,out target,out image);
                return "capture="+path+"\ntime="+seconds.ToString("R",CultureInfo.InvariantCulture)+"\nplay="+EditorApplication.isPlaying;
            }finally{
                if(image!=null){UnityEngine.Object.DestroyImmediate(image);}
                if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}
                if(previous.IsValid()&&previous.isLoaded){SceneManager.SetActiveScene(previous);}
                if(opened){EditorSceneManager.CloseScene(scene,true);}
            }
        }
    }
}
