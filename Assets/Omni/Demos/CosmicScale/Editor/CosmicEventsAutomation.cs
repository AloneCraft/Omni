using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicEvents（宇宙イベント図鑑）専用のファイル要求ブリッジ。Temp/CosmicEvents/request.txt を読み、response.txt へ結果を書きます（Tools/Invoke-CosmicEvents.ps1）。
    /// テストは CosmicScale のブリッジの test（同じテストアセンブリ）で実行します。
    /// コマンド: build | status | open | play | stop | close | pause | resume | seek:&lt;秒&gt; | scene:&lt;番号 1..&gt;[:&lt;進み 0..1&gt;] | drag:&lt;yaw&gt;:&lt;pitch&gt; |
    /// shot:&lt;番号&gt;:&lt;進み&gt; | shots（各場面の 0.15・0.5・0.85）| screen:&lt;名前&gt;（HUD を含む Game View）| timing:&lt;番号&gt;:&lt;進み&gt;:&lt;フレーム数&gt;
    /// </summary>
    [InitializeOnLoad]
    public static class CosmicEventsAutomation{
        private const string Request="Temp/CosmicEvents/request.txt";
        private const string Response="Temp/CosmicEvents/response.txt";
        public const string LogFolder="Logs/CosmicEvents";
        private const int Width=CosmicScaleAutomation.CaptureWidth,Height=CosmicScaleAutomation.CaptureHeight;
        private static double s_Next;
        private static Job s_Job;

        static CosmicEventsAutomation(){EditorApplication.update+=Poll;}

        private sealed class Job{
            public Queue<Step> Steps=new Queue<Step>();
            public StringBuilder Report=new StringBuilder();
            public int WaitUntilFrame=-1;
            public string Folder;
            public int Passed,Failed;
        }
        private sealed class Step{
            public Action Setup;
            public Func<string> Capture;
            public int Frames=6;
        }

        private static void Poll(){
            if(s_Job!=null){PollJob();return;}
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(!File.Exists(Request)){return;}
            string text=File.ReadAllText(Request).Trim();File.Delete(Request);
            try{
                if(text=="shots"){BeginShots(AllShots());return;}
                if(text.StartsWith("shot:",StringComparison.Ordinal)){string[] p=text.Split(':');BeginShots(new[]{(Index(p[1]),Number(p[2]))});return;}
                if(text.StartsWith("screen:",StringComparison.Ordinal)){BeginScreen(text.Substring(7));return;}
                if(text.StartsWith("timing:",StringComparison.Ordinal)){string[] p=text.Split(':');BeginTiming(Index(p[1]),Number(p[2]),int.Parse(p[3],CultureInfo.InvariantCulture));return;}
                Write("OK\n"+Execute(text));
            }catch(Exception e){
                Write("ERROR\n"+e);Debug.LogException(e);
            }
        }

        private static void Write(string body){Directory.CreateDirectory(Path.GetDirectoryName(Response));File.WriteAllText(Response,body);}
        private static double Number(string text)=>double.Parse(text,CultureInfo.InvariantCulture);
        /// <summary>場面の番号（1 から）を添字（0 から）へ。</summary>
        private static int Index(string text)=>Math.Clamp(int.Parse(text,CultureInfo.InvariantCulture)-1,0,CosmicEventsScript.Count-1);

        private static (int scene,double progress)[] AllShots(){
            var list=new List<(int,double)>();
            for(int i=0;i<CosmicEventsScript.Count;i++){foreach(double f in new[]{0.15,0.5,0.85}){list.Add((i,f));}}
            return list.ToArray();
        }

        internal static string Execute(string text){
            if(text=="build"){return CosmicEventsSceneBuilder.Build();}
            if(text=="status"){return Status();}
            if(text=="open"){OpenSceneSingle();return "opened "+CosmicEventsSceneBuilder.ScenePath;}
            if(text=="play"){OpenSceneSingle();EditorSceneManager.playModeStartScene=null;EditorApplication.isPlaying=true;return "entering play";}
            if(text=="stop"){EditorApplication.isPlaying=false;return "exiting play";}
            if(text=="close"){
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Play 中です。");}
                for(int i=0;i<SceneManager.sceneCount;i++){if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存の Scene があります: "+SceneManager.GetSceneAt(i).path);}}
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                return "closed";
            }
            CosmicEventsDirector director=PlayingDirector();
            if(text.StartsWith("seek:",StringComparison.Ordinal)){director.Seek(Number(text.Substring(5)));return Status();}
            if(text.StartsWith("scene:",StringComparison.Ordinal)){
                string[] p=text.Split(':');
                director.SeekScene(Index(p[1]),p.Length>2?Number(p[2]):0);
                return Status();
            }
            if(text.StartsWith("drag:",StringComparison.Ordinal)){string[] p=text.Split(':');director.SetDrag(Number(p[1]),Number(p[2]));return Status();}
            if(text=="pause"){director.Playing=false;return Status();}
            if(text=="resume"){director.Playing=true;return Status();}
            throw new ArgumentException("未知のコマンド: "+text);
        }

        private static CosmicEventsDirector PlayingDirector(){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            CosmicEventsDirector director=UnityEngine.Object.FindAnyObjectByType<CosmicEventsDirector>();
            if(director==null||!director.Started){throw new InvalidOperationException("CosmicEvents Director が開始していません。");}
            return director;
        }

        private static void OpenSceneSingle(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("既に Play 中です。");}
            Scene active=SceneManager.GetActiveScene();
            if(active.path==CosmicEventsSceneBuilder.ScenePath&&SceneManager.sceneCount==1){return;}
            var dirty=new List<string>();
            for(int i=0;i<SceneManager.sceneCount;i++){Scene scene=SceneManager.GetSceneAt(i);if(scene.isDirty){dirty.Add(string.IsNullOrEmpty(scene.path)?"(untitled)":scene.path);}}
            if(dirty.Count>0){throw new InvalidOperationException("未保存の Scene があるため CosmicEvents を開きません: "+string.Join(", ",dirty));}
            EditorSceneManager.OpenScene(CosmicEventsSceneBuilder.ScenePath,OpenSceneMode.Single);
        }

        private static string Status(){
            var text=new StringBuilder();
            text.Append("PlayMode="+EditorApplication.isPlaying+"\nActiveScene="+SceneManager.GetActiveScene().path);
            CosmicEventsDirector director=EditorApplication.isPlaying?UnityEngine.Object.FindAnyObjectByType<CosmicEventsDirector>():null;
            if(director==null||!director.Started){return text.ToString();}
            CosmicEventScene scene=CosmicEventsScript.Scenes[director.Scene];
            text.Append(FormattableString.Invariant($"\nposition={director.Position:0.###}/{CosmicEventsScript.TotalSeconds:0.#} scene={director.Scene+1}({scene.Id}) progress={director.Progress:0.####} playing={director.Playing} timeline={director.TimelineSeconds:0.###}"));
            text.Append(FormattableString.Invariant($"\nrate={director.Rate:G4} eventTime={director.EventTime:G6} distance={director.CameraDistance:G4} ev={director.ExposureEv:0.##} fade={director.Fade:0.##} language={CosmicStrings.Language}"));
            text.Append("\nBRG="+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState+" residents="+Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount);
            return text.ToString();
        }

        // ─────────────────────────── 撮影 ───────────────────────────

        private static void BeginShots((int scene,double progress)[] shots){
            CosmicEventsDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Shots/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            foreach((int scene,double progress) in shots){
                int s=scene;double f=progress;
                job.Steps.Enqueue(new Step{
                    Setup=()=>{director.InputSuppressed=true;director.Playing=false;director.SetDrag(0,0);director.SeekScene(s,f);},
                    Capture=()=>CaptureShot(director,job,s,f),
                });
            }
            Start(job);
        }

        private static void BeginScreen(string label){
            PlayingDirector();
            foreach(char c in label){if(!char.IsLetterOrDigit(c)&&c!='-'&&c!='_'&&c!='.'){throw new ArgumentException("名前は英数字・-・_・.のみです。");}}
            var job=new Job{Folder=LogFolder+"/Screens"};
            string path=Path.GetFullPath(job.Folder+"/"+label+".png");
            job.Steps.Enqueue(new Step{Setup=()=>{if(File.Exists(path)){File.Delete(path);}ScreenCapture.CaptureScreenshot(path);},Capture=()=>"",Frames=3});
            job.Steps.Enqueue(new Step{Setup=()=>{},Capture=()=>"screen="+path+" exists="+File.Exists(path),Frames=10});
            Start(job);
        }

        private static void BeginTiming(int scene,double progress,int frames){
            CosmicEventsDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Timing"};
            var samples=new List<double>();
            job.Steps.Enqueue(new Step{Setup=()=>{director.InputSuppressed=true;director.Playing=false;director.SeekScene(scene,progress);},Capture=()=>"",Frames=10});
            for(int i=0;i<frames;i++){job.Steps.Enqueue(new Step{Setup=()=>{},Capture=()=>{samples.Add(Time.unscaledDeltaTime*1000.0);return null;},Frames=1});}
            job.Steps.Enqueue(new Step{Setup=()=>{},Frames=0,Capture=()=>{
                samples.Sort();
                double mean=samples.Average(),p95=samples[(int)(samples.Count*0.95)];
                return FormattableString.Invariant($"timing scene={scene+1} progress={progress:0.###} frames={samples.Count} mean={mean:0.00}ms p95={p95:0.00}ms max={samples[samples.Count-1]:0.00}ms");
            }});
            Start(job);
        }

        private static void Start(Job job){Directory.CreateDirectory(job.Folder);s_Job=job;}

        private static void PollJob(){
            Job job=s_Job;
            try{
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("撮影中に Play が終了しました。");}
                if(job.WaitUntilFrame<0){
                    if(job.Steps.Count==0){Finish(job);return;}
                    Step next=job.Steps.Peek();
                    next.Setup();
                    job.WaitUntilFrame=Time.frameCount+next.Frames;return;
                }
                if(Time.frameCount<job.WaitUntilFrame){return;}
                Step step=job.Steps.Dequeue();job.WaitUntilFrame=-1;
                string line=step.Capture();
                if(!string.IsNullOrEmpty(line)){job.Report.AppendLine(line);}
            }catch(Exception e){
                s_Job=null;RestoreInput();
                Write("ERROR\n"+job.Report+"\n"+e);Debug.LogException(e);
            }
        }

        private static void Finish(Job job){
            s_Job=null;RestoreInput();
            string summary=FormattableString.Invariant($"passed={job.Passed} failed={job.Failed} folder={Path.GetFullPath(job.Folder)}");
            File.WriteAllText(job.Folder+"/summary.txt",summary+"\n"+job.Report);
            Write((job.Failed>0?"ERROR\n":"OK\n")+summary+"\n"+job.Report+Status());
        }

        private static void RestoreInput(){
            CosmicEventsDirector director=EditorApplication.isPlaying?UnityEngine.Object.FindAnyObjectByType<CosmicEventsDirector>():null;
            if(director!=null){director.InputSuppressed=false;}
        }

        /// <summary>撮影: PNG（ポストエフェクトあり）と、線形値の検査（NaN/Inf が 0 なら合格。描画の量を記録）。</summary>
        private static string CaptureShot(CosmicEventsDirector director,Job job,int scene,double progress){
            Camera camera=director.RenderCamera;
            string label=FormattableString.Invariant($"s{scene+1:00}-{CosmicEventsScript.Scenes[scene].Id}-{progress:0.00}");
            CosmicScaleAutomation.RenderPng(camera,job.Folder,label);
            float[] pixels=CosmicScaleAutomation.RenderLinear(camera);
            int nonFinite=0,lit=0;
            for(int i=0;i<Width*Height;i++){
                float r=pixels[i*3],g=pixels[i*3+1],b=pixels[i*3+2];
                if(float.IsNaN(r)||float.IsNaN(g)||float.IsNaN(b)||float.IsInfinity(r)||float.IsInfinity(g)||float.IsInfinity(b)){nonFinite++;continue;}
                if(0.2126f*r+0.7152f*g+0.0722f*b>0.01f){lit++;}
            }
            bool pass=nonFinite==0;
            if(pass){job.Passed++;}else{job.Failed++;}
            return FormattableString.Invariant($"{label}: {(pass?"PASS":"FAIL")} nonFinite={nonFinite} lit={lit} rate={director.Rate:G4} eventTime={director.EventTime:G4} distance={director.CameraDistance:G4}");
        }
    }
}
