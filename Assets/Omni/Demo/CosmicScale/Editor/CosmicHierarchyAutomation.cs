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
    /// CosmicHierarchy 専用のファイル要求ブリッジ。Temp/CosmicHierarchy/request.txt を読み、response.txt へ結果を書きます（Tools/Invoke-CosmicHierarchy.ps1）。
    /// CosmicScale のブリッジ（Temp/CosmicScale）とは別のファイルを使います。テストは CosmicScale のブリッジの test（同じテストアセンブリ）で実行します。
    /// コマンド: build | status | open | play | stop | close | seek:&lt;u&gt; | epoch:&lt;J2000 からの秒 | ISO 8601&gt; | drag:&lt;yaw&gt;:&lt;pitch&gt; | pause | resume |
    /// shots | shot:&lt;u&gt; | screen:&lt;名前&gt; | timing:&lt;u&gt;:&lt;フレーム数&gt; | lens:&lt;u&gt;（レンズあり・なしの差分）
    /// </summary>
    [InitializeOnLoad]
    public static class CosmicHierarchyAutomation{
        private const string Request="Temp/CosmicHierarchy/request.txt";
        private const string Response="Temp/CosmicHierarchy/response.txt";
        public const string LogFolder="Logs/CosmicHierarchy";
        /// <summary>撮影と受入で固定する時刻（2026-01-01 00:00 UTC。月・地球の配置を再現するため）。</summary>
        public static double FixedEpoch=>CosmicOrbit.SecondsSinceJ2000(CosmicHierarchySceneBuilder.BuildEpoch);
        private const int Width=CosmicScaleAutomation.CaptureWidth,Height=CosmicScaleAutomation.CaptureHeight;
        private static double s_Next;
        private static Job s_Job;

        static CosmicHierarchyAutomation(){EditorApplication.update+=Poll;}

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
                if(text=="shots"){BeginShots(ShotPositions());return;}
                if(text.StartsWith("shot:",StringComparison.Ordinal)){BeginShots(new[]{Number(text.Substring(5))});return;}
                if(text.StartsWith("screen:",StringComparison.Ordinal)){BeginScreen(text.Substring(7));return;}
                if(text.StartsWith("timing:",StringComparison.Ordinal)){string[] p=text.Split(':');BeginTiming(Number(p[1]),int.Parse(p[2],CultureInfo.InvariantCulture));return;}
                if(text.StartsWith("lens:",StringComparison.Ordinal)){BeginLens(Number(text.Substring(5)));return;}
                if(text.StartsWith("plunge:",StringComparison.Ordinal)){BeginPlunge(text.Substring(7));return;}
                if(text.StartsWith("flyby-shots:",StringComparison.Ordinal)){BeginFlybyShots(text.Substring(12));return;}
                if(text.StartsWith("plunge-shadow:",StringComparison.Ordinal)){BeginPlungeShadow(text.Substring(14));return;}
                Write("OK\n"+Execute(text));
            }catch(Exception e){
                Write("ERROR\n"+e);Debug.LogException(e);
            }
        }

        private static void Write(string body){Directory.CreateDirectory(Path.GetDirectoryName(Response));File.WriteAllText(Response,body);}
        private static double Number(string text)=>double.Parse(text,CultureInfo.InvariantCulture);

        /// <summary>受入ショット: 各場面と、場面の間（+0.5）。</summary>
        public static double[] ShotPositions(){
            var list=new List<double>();
            for(int k=0;k<CosmicHierarchyShot.Keys.Length;k++){list.Add(k);if(k+1<CosmicHierarchyShot.Keys.Length){list.Add(k+0.5);}}
            return list.ToArray();
        }

        internal static string Execute(string text){
            if(text=="build"){return CosmicHierarchySceneBuilder.Build();}
            if(text.StartsWith("flyby-seed:",StringComparison.Ordinal)){
                CosmicHierarchyDirector playing=PlayingDirector();
                playing.FixFlybySeed(int.Parse(text.Substring(11),NumberStyles.Integer,CultureInfo.InvariantCulture));
                return FlybySummary(playing);
            }
            if(text=="build-windows"){return CosmicHierarchyPlayerBuilder.BuildWindows();}
            if(text=="build-webgpu"){return CosmicHierarchyPlayerBuilder.BuildWebGpu();}
            if(text=="status"){return Status();}
            if(text=="open"){OpenSceneSingle();return "opened "+CosmicHierarchySceneBuilder.ScenePath;}
            if(text=="play"){OpenSceneSingle();EditorApplication.isPlaying=true;return "entering play";}
            if(text=="stop"){EditorApplication.isPlaying=false;return "exiting play";}
            if(text=="close"){
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Play 中です。");}
                for(int i=0;i<SceneManager.sceneCount;i++){if(SceneManager.GetSceneAt(i).isDirty){throw new InvalidOperationException("未保存の Scene があります: "+SceneManager.GetSceneAt(i).path);}}
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                return "closed";
            }
            CosmicHierarchyDirector director=PlayingDirector();
            if(text.StartsWith("seek:",StringComparison.Ordinal)){director.Seek(Number(text.Substring(5)));return Status();}
            if(text.StartsWith("epoch:",StringComparison.Ordinal)){director.SetSimulationTime(CosmicHierarchyDirector.ParseEpoch(text.Substring(6),DateTime.UtcNow));return Status();}
            if(text.StartsWith("drag:",StringComparison.Ordinal)){string[] p=text.Split(':');director.SetDrag(Number(p[1]),Number(p[2]));return Status();}
            if(text.StartsWith("show:",StringComparison.Ordinal)){
                // 検証用: show:<役割ID の前方一致>:<0|1> で、生成物の Renderer を Play 中だけ出し入れします（描画の切り分け）。
                string[] parts=text.Split(':');
                if(parts.Length!=3){throw new ArgumentException("show:<Id>:<0|1>");}
                bool on=parts[2]=="1";var names=new List<string>();
                foreach(CosmicScaleGeneratedRole role in UnityEngine.Object.FindObjectsByType<CosmicScaleGeneratedRole>(FindObjectsInactive.Include)){
                    // Renderer.enabled では Radial の描画が消えなかったため、GameObject ごと出し入れします（CosmicScale の show と同じ）。
                    if(role.GetComponent<Renderer>()!=null&&role.Id.StartsWith(parts[1],StringComparison.Ordinal)){role.gameObject.SetActive(on);names.Add(role.Id);}
                }
                return "show "+parts[1]+"="+on+" "+string.Join(",",names);
            }
            if(text=="pause"){director.Playing=false;return Status();}
            if(text=="resume"){director.Playing=true;return Status();}
            throw new ArgumentException("未知のコマンド: "+text);
        }

        private static CosmicHierarchyDirector PlayingDirector(){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます（play を先に実行してください）。");}
            CosmicHierarchyDirector director=UnityEngine.Object.FindAnyObjectByType<CosmicHierarchyDirector>();
            if(director==null||!director.Started){throw new InvalidOperationException("CosmicHierarchy Director が開始していません。");}
            return director;
        }

        private static void OpenSceneSingle(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("既に Play 中です。");}
            Scene active=SceneManager.GetActiveScene();
            if(active.path==CosmicHierarchySceneBuilder.ScenePath&&SceneManager.sceneCount==1){return;}
            var dirty=new List<string>();
            for(int i=0;i<SceneManager.sceneCount;i++){Scene scene=SceneManager.GetSceneAt(i);if(scene.isDirty){dirty.Add(string.IsNullOrEmpty(scene.path)?"(untitled)":scene.path);}}
            if(dirty.Count>0){throw new InvalidOperationException("未保存の Scene があるため CosmicHierarchy を開きません: "+string.Join(", ",dirty));}
            EditorSceneManager.OpenScene(CosmicHierarchySceneBuilder.ScenePath,OpenSceneMode.Single);
        }

        private static string Status(){
            var text=new StringBuilder();
            text.Append("PlayMode="+EditorApplication.isPlaying+"\nActiveScene="+SceneManager.GetActiveScene().path);
            CosmicHierarchyDirector director=EditorApplication.isPlaying?UnityEngine.Object.FindAnyObjectByType<CosmicHierarchyDirector>():null;
            if(director==null||!director.Started){return text.ToString();}
            CosmicHierarchyState state=director.State;
            CosmicHierarchyKey key=CosmicHierarchyShot.Keys[Math.Clamp(state.Key,0,CosmicHierarchyShot.Keys.Length-1)];
            text.Append(FormattableString.Invariant($"\nU={state.U:0.####} key={state.Key}({key.CaptionId}) playing={director.Playing} T={state.Time:R} rate={state.TimeRate:0.###e0} lens={state.LensActive}"));
            text.Append("\nCameraLogical="+state.CameraPosition.X+" "+state.CameraPosition.Y+" "+state.CameraPosition.Z);
            text.Append(FormattableString.Invariant($"\nDistance={state.Distance:R} ev={state.ExposureEv:0.###} drag=({director.DragYaw:0.#},{director.DragPitch:0.#}) language={CosmicStrings.Language}"));
            text.Append("\nBRG="+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState+" residents="+Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount);
            text.Append("\nLensPass enqueued="+CosmicLensPass.EnqueuedCount+" recorded="+CosmicLensPass.RecordedCount);
            GameObject musicObject=GameObject.Find("CosmicHierarchy Music");
            AudioSource source=musicObject!=null?musicObject.GetComponent<AudioSource>():null;
            text.Append("\nMusic="+(source==null?"none":(source.isPlaying?"playing":"stopped")+" mute="+source.mute+" clip="+(source.clip!=null?source.clip.name:"null")));
            return text.ToString();
        }

        // ─────────────────────────── 撮影 ───────────────────────────

        private static void BeginShots(double[] positions){
            CosmicHierarchyDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Shots/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            foreach(double u in positions){
                double position=u;
                job.Steps.Enqueue(new Step{
                    Setup=()=>{director.InputSuppressed=true;director.Playing=false;director.SetDrag(0,0);director.SetSimulationTime(FixedEpoch);director.Seek(position);},
                    Capture=()=>CaptureShot(director,job,position),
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

        private static void BeginTiming(double u,int frames){
            CosmicHierarchyDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Timing"};
            var samples=new List<double>();var gpu=new List<double>();var timings=new FrameTiming[1];
            job.Steps.Enqueue(new Step{Setup=()=>{director.InputSuppressed=true;director.Playing=false;director.Seek(u);},Capture=()=>"",Frames=10});
            for(int i=0;i<frames;i++){job.Steps.Enqueue(new Step{Setup=()=>{},Capture=()=>{
                samples.Add(Time.unscaledDeltaTime*1000.0);
                FrameTimingManager.CaptureFrameTimings();
                if(FrameTimingManager.GetLatestTimings(1,timings)>0&&timings[0].gpuFrameTime>0){gpu.Add(timings[0].gpuFrameTime);}
                return null;
            },Frames=1});}
            job.Steps.Enqueue(new Step{Setup=()=>{},Frames=0,Capture=()=>{
                samples.Sort();gpu.Sort();
                double mean=samples.Average(),p95=samples[(int)(samples.Count*0.95)],p99=samples[Math.Min(samples.Count-1,(int)(samples.Count*0.99))];
                string gpuText=gpu.Count>0?FormattableString.Invariant($" gpuMean={gpu.Average():0.00}ms gpuP95={gpu[(int)(gpu.Count*0.95)]:0.00}ms"):" gpu=unavailable";
                return FormattableString.Invariant($"timing u={u:0.###} frames={samples.Count} mean={mean:0.00}ms p95={p95:0.00}ms p99={p99:0.00}ms max={samples[samples.Count-1]:0.00}ms")+gpuText;
            }});
            Start(job);
        }

        /// <summary>
        /// 重力レンズの差分: 同じ u で、レンズのパスあり・なし（ブラックホールの材質の表示の重みを一時的に 0）を撮り、
        /// ブラックホールの中心からの半径ごとに、明るさが変わった画素の数を数えます（背景の天体が曲がっていれば輪の半径で増える）。
        /// </summary>
        private static void BeginLens(double u){
            CosmicHierarchyDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Lens/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            float[] with=null;
            job.Steps.Enqueue(new Step{Setup=()=>{director.InputSuppressed=true;director.Playing=false;director.SetDrag(0,0);director.SetSimulationTime(FixedEpoch);director.Seek(u);},
                Capture=()=>{with=CosmicScaleAutomation.RenderLinear(director.RenderCamera);CosmicScaleAutomation.RenderPng(director.RenderCamera,job.Folder,"lens-on");return "";}});
            Renderer hole=FindRenderer("SgrA Body");
            job.Steps.Enqueue(new Step{Setup=()=>{if(hole!=null){hole.gameObject.SetActive(false);}},Capture=()=>{
                float[] without=CosmicScaleAutomation.RenderLinear(director.RenderCamera);
                CosmicScaleAutomation.RenderPng(director.RenderCamera,job.Folder,"lens-off");
                if(hole!=null){hole.gameObject.SetActive(true);}
                return LensReport(director,with,without);
            }});
            Start(job);
        }

        /// <summary>
        /// 突入の撮影: plunge:&lt;固有時 Rs/c をカンマ区切り&gt;。各時点で PNG と線形値の検査（NaN、画面の明るさ）を書きます。
        /// 「all」なら、地平面の手前・横断・内側を含む代表の時点を撮ります。
        /// </summary>
        private static void BeginPlunge(string spec){
            CosmicHierarchyDirector director=PlayingDirector();
            CosmicPlungeTrajectory trajectory=CosmicPlungeTrajectory.Default;
            double[] taus;
            if(spec=="all"){
                double h=trajectory.HorizonTau;
                taus=new[]{0,h*0.5,h-40,h-10,h-3,h-0.5,h+0.05,h+0.15,h+0.3,trajectory.Duration-0.02};
            }else{taus=spec.Split(',').Select(Number).ToArray();}
            var job=new Job{Folder=LogFolder+"/Plunge/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            foreach(double tau in taus){
                double value=tau;
                job.Steps.Enqueue(new Step{
                    Setup=()=>{director.InputSuppressed=true;director.Playing=false;director.SetSimulationTime(FixedEpoch);director.SeekPlunge(value);},
                    Capture=()=>{
                        string label="tau"+value.ToString("0000.00",CultureInfo.InvariantCulture);
                        CosmicScaleAutomation.RenderPng(director.RenderCamera,job.Folder,label);
                        float[] pixels=CosmicScaleAutomation.RenderLinear(director.RenderCamera);
                        int nonFinite=0,lit=0;
                        for(int i=0;i<pixels.Length;i+=3){
                            float r=pixels[i],g=pixels[i+1],b=pixels[i+2];
                            if(float.IsNaN(r+g+b)||float.IsInfinity(r+g+b)){nonFinite++;continue;}
                            if(0.2126f*r+0.7152f*g+0.0722f*b>0.01f){lit++;}
                        }
                        CosmicPlungeSample sample=director.PlungeSample;
                        bool passed=nonFinite==0&&lit>0;
                        if(passed){job.Passed++;}else{job.Failed++;}
                        return FormattableString.Invariant($"{label} r={sample.Radius:0.000}Rs betaR={sample.BetaRadial:0.000} betaT={sample.BetaTangential:0.000}: {(passed?"PASS":"FAIL")} nonFinite={nonFinite} lit={lit}");
                    },
                });
            }
            Start(job);
        }

        /// <summary>
        /// 突入の影の検算: plunge-shadow:&lt;半径 Rs をカンマ区切り&gt;。検算の表示（無限遠へ出る光は白、捕まる光は黒）で撮り、黒い画素の数を、
        /// 雨粒の観測者の影の縁を光行差でカメラの系へ移して投影した多角形の面積（CosmicPlungeOptics）と比べます。差 3% 以内で合格。
        /// </summary>
        private static void BeginPlungeShadow(string spec){
            CosmicHierarchyDirector director=PlayingDirector();
            CosmicPlungeTrajectory trajectory=CosmicPlungeTrajectory.Default;
            var job=new Job{Folder=LogFolder+"/PlungeShadow/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            foreach(double radius in spec.Split(',').Select(Number)){
                double tau=trajectory.TauAtRadius(radius);
                job.Steps.Enqueue(new Step{
                    Setup=()=>{director.InputSuppressed=true;director.Playing=false;director.SetSimulationTime(FixedEpoch);director.PlungeDiagnostic=true;director.SeekPlunge(tau);},
                    Capture=()=>{
                        string label="r"+radius.ToString("000.00",CultureInfo.InvariantCulture);
                        CosmicScaleAutomation.RenderPng(director.RenderCamera,job.Folder,label);
                        float[] pixels=CosmicScaleAutomation.RenderLinear(director.RenderCamera);
                        double expected=director.PlungeShadowAreaPixels(CosmicScaleAutomation.CaptureWidth,CosmicScaleAutomation.CaptureHeight);
                        director.PlungeDiagnostic=false;
                        float max=0;
                        for(int i=0;i<pixels.Length;i+=3){max=Math.Max(max,0.2126f*pixels[i]+0.7152f*pixels[i+1]+0.0722f*pixels[i+2]);}
                        int dark=0,nonFinite=0;
                        for(int i=0;i<pixels.Length;i+=3){
                            float l=0.2126f*pixels[i]+0.7152f*pixels[i+1]+0.0722f*pixels[i+2];
                            if(float.IsNaN(l)||float.IsInfinity(l)){nonFinite++;continue;}
                            if(l<0.5f*max){dark++;}
                        }
                        double ratio=dark/Math.Max(expected,1);
                        bool passed=nonFinite==0&&max>0&&Math.Abs(ratio-1)<0.03;
                        if(double.IsNaN(expected)){
                            // 影の縁の一部がカメラの後ろ: 面積で比べられない（失敗にも合格にも数えない）。
                            return FormattableString.Invariant($"{label} tau={tau:0.00}: SKIP shadow edge behind the camera darkPx={dark} nonFinite={nonFinite}");
                        }
                        if(passed){job.Passed++;}else{job.Failed++;}
                        CosmicPlungeSample sample=director.PlungeSample;
                        return FormattableString.Invariant($"{label} tau={tau:0.00} r={sample.Radius:0.000}Rs psiRaindrop={CosmicPlungeOptics.RaindropShadowAngle(sample.Radius)*180/Math.PI:0.000}deg alphaStatic={CosmicPlungeOptics.StaticShadowAngle(sample.Radius)*180/Math.PI:0.000}deg: {(passed?"PASS":"FAIL")} darkPx={dark} expectedPx={expected:0} ratio={ratio:0.0000} nonFinite={nonFinite}");
                    },
                });
            }
            Start(job);
        }

        /// <summary>通過天体の一覧の要約（種、種類ごとの数、最初の数件）。</summary>
        private static string FlybySummary(CosmicHierarchyDirector director){
            var text=new StringBuilder();
            text.Append(FormattableString.Invariant($"seed={director.FlybySeed} events={director.Flybys.Count}"));
            foreach(var group in director.Flybys.GroupBy(e=>e.Info.Id).OrderBy(g=>g.Key)){text.Append(" "+group.Key+"="+group.Count());}
            return text.ToString();
        }

        /// <summary>
        /// 通過天体の撮影: flyby-shots:&lt;件数&gt;。今の種の一覧から、型ごとに 1 つ選び、目に留まる範囲の中で最も目に留まる u を探して
        /// PNG を撮ります（カメラの描画だけ、HUD は screen: で）。
        /// </summary>
        private static void BeginFlybyShots(string spec){
            CosmicHierarchyDirector director=PlayingDirector();
            int limit=int.Parse(spec,NumberStyles.Integer,CultureInfo.InvariantCulture);
            var job=new Job{Folder=LogFolder+"/Flyby/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            // 種類（型）ごとに 1 つ、目に留まる距離 ÷ 最接近の距離が最も大きいもの（近くを通る明るい・大きいもの）を選びます。
            var picked=new List<int>();
            foreach(var group in Enumerable.Range(0,director.Flybys.Count).GroupBy(i=>director.Flybys[i].Class).OrderBy(g=>g.Key)){
                if(picked.Count>=limit){break;}
                picked.Add(group.OrderByDescending(i=>{
                    CosmicFlybyEvent e=director.Flybys[i];
                    return CosmicFlybyModel.NotableRange(e.Info.Kind,e.AbsoluteMagnitude,e.Diameter)/Math.Max(e.Closest,1);
                }).First());
            }
            foreach(int index in picked){
                int target=index;
                job.Steps.Enqueue(new Step{
                    Setup=()=>{
                        director.InputSuppressed=true;director.Playing=false;director.SetSimulationTime(FixedEpoch);
                        CosmicFlybyEvent e=director.Flybys[target];
                        // 目に留まる範囲の中で、画面の内側にあり、最も目に留まる（明るい・大きい）u を探します（最接近は真横で画面の外）。
                        double best=e.U,bestScore=-1;
                        double tanHalf=Math.Tan(CosmicHierarchyShot.VerticalFovDegrees*Math.PI/360);
                        for(int k=0;k<=60;k++){
                            double u=e.U-e.Window+2*e.Window*k/60.0;
                            director.Seek(u);
                            CosmicHierarchyState state=director.State;
                            Quaternion inverse=Quaternion.Inverse(state.CameraRotation.ToUnity());
                            foreach(CosmicFlybyView v in director.VisibleFlybys){
                                if(v.Event!=target||v.Score<=bestScore){continue;}
                                CosmicLabelPlacement p=CosmicLabelProjection.Project(state.CameraPosition,inverse,tanHalf,CosmicScaleAutomation.CaptureWidth,CosmicScaleAutomation.CaptureHeight,v.Position,Math.Max(v.Radius,1),out _,out _);
                                if(!p.Visible||p.X<60||p.X>CosmicScaleAutomation.CaptureWidth-60||p.Y<60||p.Y>CosmicScaleAutomation.CaptureHeight-60){continue;}
                                bestScore=v.Score;best=u;
                            }
                        }
                        director.Seek(best);
                    },
                    Capture=()=>{
                        CosmicFlybyEvent e=director.Flybys[target];
                        string label=FormattableString.Invariant($"{e.Info.Id}-u{director.U:00.000}");
                        CosmicScaleAutomation.RenderPng(director.RenderCamera,job.Folder,label);
                        bool visible=director.VisibleFlybys.Any(v=>v.Event==target);
                        if(visible){job.Passed++;}else{job.Failed++;}
                        return FormattableString.Invariant($"{label} closest={e.Closest/CosmicHierarchyCatalog.Parsec:0.###}pc M={e.AbsoluteMagnitude:0.0} diameter={e.Diameter/CosmicHierarchyCatalog.Parsec:0.###}pc: {(visible?"PASS":"FAIL")}");
                    },
                });
            }
            Start(job);
        }

        private static Renderer FindRenderer(string id){
            foreach(CosmicScaleGeneratedRole role in UnityEngine.Object.FindObjectsByType<CosmicScaleGeneratedRole>(FindObjectsInactive.Include)){
                if(role.Id==id){return role.GetComponent<Renderer>();}
            }
            return null;
        }

        private static string LensReport(CosmicHierarchyDirector director,float[] with,float[] without){
            CosmicHierarchyState state=director.State;
            int hole=CosmicHierarchyCatalog.IndexOf("SgrA");
            CosmicLabelPlacement p=CosmicLabelProjection.Project(state.CameraPosition,Quaternion.Inverse(state.CameraRotation.ToUnity()),Math.Tan(CosmicHierarchyShot.VerticalFovDegrees*Math.PI/360),
                Width,Height,state.World[hole],CosmicHierarchyCatalog.All[hole].Radius,out _,out _);
            const int bins=24;
            var changed=new int[bins];int nonFinite=0;
            double maxRadius=Height*0.5;
            for(int y=0;y<Height;y++){
                for(int x=0;x<Width;x++){
                    int i=(y*Width+x)*3;
                    float a=0.2126f*with[i]+0.7152f*with[i+1]+0.0722f*with[i+2];
                    float b=0.2126f*without[i]+0.7152f*without[i+1]+0.0722f*without[i+2];
                    if(float.IsNaN(a)||float.IsInfinity(a)){nonFinite++;continue;}
                    if(Math.Abs(a-b)<0.02f){continue;}
                    double dx=x+0.5-p.X,dy=(Height-1-y)+0.5-p.Y;
                    int bin=(int)(Math.Sqrt(dx*dx+dy*dy)/maxRadius*bins);
                    if(bin>=0&&bin<bins){changed[bin]++;}
                }
            }
            var text=new StringBuilder(FormattableString.Invariant($"lens u={state.U:0.###} center=({p.X:0},{p.Y:0}) shadowRadiusPx={p.RadiusPixels*2.598:0.0} nonFinite={nonFinite}\nchanged pixels by radius (bin = {maxRadius/bins:0.#} px):"));
            for(int b=0;b<bins;b++){text.Append(FormattableString.Invariant($" {changed[b]}"));}
            return text.ToString();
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
            CosmicHierarchyDirector director=EditorApplication.isPlaying?UnityEngine.Object.FindAnyObjectByType<CosmicHierarchyDirector>():null;
            if(director!=null){director.InputSuppressed=false;}
        }

        /// <summary>
        /// 受入ショット: PNG（ポストエフェクトあり）と、黒背景・ポストエフェクトなしの線形値の検査。
        /// 合格条件: NaN/Inf が 0、注視点の投影位置のまわり（場面の枠取りの半径、最低 6 画素）に描画があること（背景だけの画像は不合格）。
        /// </summary>
        private static string CaptureShot(CosmicHierarchyDirector director,Job job,double u){
            Camera camera=director.RenderCamera;
            string label="u"+u.ToString("00.00",CultureInfo.InvariantCulture);
            string png=CosmicScaleAutomation.RenderPng(camera,job.Folder,label);
            float[] pixels=CosmicScaleAutomation.RenderLinear(camera);
            CosmicHierarchyState state=director.State;
            // 場面の途中では注視点が前後の天体の間を移るので、前後どちらかの注視天体（画面内にあるもの）のまわりに描画があれば合格にします。
            int k0=Math.Clamp((int)Math.Floor(u),0,CosmicHierarchyShot.Keys.Length-1),k1=Math.Clamp((int)Math.Ceiling(u),0,CosmicHierarchyShot.Keys.Length-1);
            int key=Math.Clamp((int)Math.Round(u),0,CosmicHierarchyShot.Keys.Length-1);
            var targets=new List<CosmicLabelPlacement>();
            var nearScales=new List<double>();
            foreach(int k in new[]{k0,k1}){
                int pivot=CosmicHierarchyCatalog.IndexOf(CosmicHierarchyShot.Keys[k].Pivot);
                CosmicLabelPlacement q=CosmicLabelProjection.Project(state.CameraPosition,Quaternion.Inverse(state.CameraRotation.ToUnity()),Math.Tan(CosmicHierarchyShot.VerticalFovDegrees*Math.PI/360),
                    Width,Height,state.World[pivot],CosmicHierarchyCatalog.All[pivot].Radius,out _,out _);
                if(q.Visible&&q.X>=0&&q.X<Width&&q.Y>=0&&q.Y<Height){
                    targets.Add(q);
                    // ブラックホールは影（事象の地平面の半径の 3√3/2 ≈ 2.6 倍）の中が真っ黒なのが正しいので、影の外の光の輪まで（3.5 倍）を見ます。
                    nearScales.Add(CosmicHierarchyCatalog.All[pivot].Visual==CosmicNodeVisual.BlackHole?3.5:1);
                }
            }
            CosmicLabelPlacement p=targets.Count>0?targets[0]:default;
            int nonFinite=0,lit=0,litNear=0;
            for(int y=0;y<Height;y++){
                for(int x=0;x<Width;x++){
                    int i=(y*Width+x)*3;
                    float r=pixels[i],g=pixels[i+1],b=pixels[i+2];
                    if(float.IsNaN(r)||float.IsNaN(g)||float.IsNaN(b)||float.IsInfinity(r)||float.IsInfinity(g)||float.IsInfinity(b)){nonFinite++;continue;}
                    if(0.2126f*r+0.7152f*g+0.0722f*b>0.01f){
                        lit++;
                        for(int n=0;n<targets.Count;n++){
                            CosmicLabelPlacement t=targets[n];
                            double radius=Math.Max(Math.Min(t.RadiusPixels*nearScales[n],Height*0.45),6);
                            double dx=x+0.5-t.X,dy=(Height-1-y)+0.5-t.Y;
                            if(dx*dx+dy*dy<=radius*radius*1.2){litNear++;break;}
                        }
                    }
                }
            }
            // 場面の間で、前後の注視天体がどちらも1画素未満（光点も消える距離）のときは、何も写らないのが正しい状態です。
            // カメラがその天体（体積）の中にいるときも、その天体は描かれません（半径の画素が非常に大きくなる）。
            bool subpixel=u!=Math.Round(u)&&targets.TrueForAll(q=>q.RadiusPixels<1||q.RadiusPixels>1e6);
            bool passed=nonFinite==0&&(litNear>0||subpixel);
            if(passed){job.Passed++;}else{job.Failed++;}
            string line=FormattableString.Invariant($"{label} {CosmicHierarchyShot.Keys[key].Pivot}: {(passed?"PASS":"FAIL")} nonFinite={nonFinite} lit={lit} litNear={litNear} pivotPx=({p.X:0},{p.Y:0}) r={p.RadiusPixels:0.0}{(subpixel?" subpixel":"")}");
            File.WriteAllText(job.Folder+"/"+label+".txt",line+"\npng="+png+"\n");
            return line;
        }
    }
}
