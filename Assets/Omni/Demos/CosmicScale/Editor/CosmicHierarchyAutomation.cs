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
                if(text.StartsWith("relativity:",StringComparison.Ordinal)){BeginRelativity(text.Substring(11));return;}
                if(text.StartsWith("luma:",StringComparison.Ordinal)){BeginLuma(text.Substring(5));return;}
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

        private static string BoundsReport(){
            var report=new StringBuilder();int total=0,flagged=0;
            foreach(Renderer renderer in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include)){
                total++;
                Bounds b=renderer.bounds;
                bool finite=float.IsFinite(b.center.x)&&float.IsFinite(b.center.y)&&float.IsFinite(b.center.z)&&float.IsFinite(b.extents.x)&&float.IsFinite(b.extents.y)&&float.IsFinite(b.extents.z);
                float far=finite?Mathf.Max(Mathf.Abs(b.center.x),Mathf.Abs(b.center.y),Mathf.Abs(b.center.z)):float.PositiveInfinity;
                float size=finite?Mathf.Max(b.extents.x,b.extents.y,b.extents.z):float.PositiveInfinity;
                if(finite&&far<1e15f&&size<1e15f){continue;}
                flagged++;
                Transform t=renderer.transform;string path=t.name;for(Transform p=t.parent;p!=null;p=p.parent){path=p.name+"/"+path;}
                report.AppendLine(FormattableString.Invariant($"{path} [{renderer.GetType().Name}] active={renderer.gameObject.activeInHierarchy} enabled={renderer.enabled} center={b.center} extents={b.extents} position={t.position} lossyScale={t.lossyScale}"));for(Transform a=t;a!=null;a=a.parent){var la=a.GetComponent<Omni.Logical.Transform>();string w="-";if(la!=null&&la.TryGetWorldAffine(out Omni.Logical.Position3 wp,out _)){w=wp.Value.ToString();}report.AppendLine(FormattableString.Invariant($"   {a.name} local={a.localPosition} logical={(la!=null?la.LocalPosition.ToString():"-")} world={w} proxy={(la!=null&&la.IsPoseNeutralizedForFiniteProxy)} placeholder={(la!=null&&la.IsUnityTransformPlaceholder)}"));}
            }
            return FormattableString.Invariant($"renderers={total} flagged={flagged}\n")+report;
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
            // 診断: 読み込んだ Scene の描画物のうち、世界の境界が有限でない・原点から遠い(1e15 m 超)・大きい(1e15 m 超)ものを並べる(Invalid worldAABB の切り分け)。
            if(text=="bounds"){return BoundsReport();}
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
            if(text.StartsWith("view:",StringComparison.Ordinal)){director.SetRelativity(text.Substring(5)=="1");return Status();}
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
            text.Append(FormattableString.Invariant($"\nU={state.U:0.####} key={state.Key}({key.CaptionId}) playing={director.Playing} T={state.Time:R} rate={state.TimeRate:0.###e0} lens={state.LensActive} timeline={director.TimelineSeconds:0.###} plunging={director.Plunging} tau={director.PlungeTau:0.###} lap={director.Lap}"));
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

        /// <summary>
        /// 光速に近い旅の撮影: relativity:&lt;u をカンマ区切り&gt;。各 u で、描き替えなし（view:0 と同じ）と、描き替えありで自動再生の速さを β に固定した画面を撮り、
        /// 画面の中央（縦横 30%）と全体の明るさ・B/R の比を記録します。合格条件: NaN/Inf が 0、両方に描画があること、
        /// 静止系で描いた画面に式を当てた結果とシェーダーの出力が中央で一致すること（<see cref="RelativityReference"/>）。
        /// 中央の B/R は光行差で中央に入る景色そのものが変わるので、合否には使いません（2026-10-05、接近の場面で D &gt; 1 でも下がった）。
        /// </summary>
        private static void BeginRelativity(string spec){
            CosmicHierarchyDirector director=PlayingDirector();
            var job=new Job{Folder=LogFolder+"/Relativity/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            foreach(double u in spec.Split(',').Select(Number)){
                double position=u;
                float[] off=null;
                string label="u"+position.ToString("00.00",CultureInfo.InvariantCulture);
                job.Steps.Enqueue(new Step{
                    Setup=()=>{director.InputSuppressed=true;director.Playing=false;director.SetDrag(0,0);director.SetSimulationTime(FixedEpoch);director.SetRelativity(false);director.Seek(position);},
                    Capture=()=>{off=CosmicScaleAutomation.RenderLinear(director.RenderCamera);CosmicScaleAutomation.RenderPng(director.RenderCamera,job.Folder,label+"-lap1");return "";},
                });
                job.Steps.Enqueue(new Step{
                    Setup=()=>{director.SetRelativity(true);director.Seek(position);director.PinTravelVelocity();},
                    Capture=()=>{
                        float[] on=CosmicScaleAutomation.RenderLinear(director.RenderCamera);
                        CosmicScaleAutomation.RenderPng(director.RenderCamera,job.Folder,label+"-lap2");
                        float[] rest;
                        try{CosmicLensPass.SuppressRelativity=true;rest=CosmicScaleAutomation.RenderLinear(director.RenderCamera);}
                        finally{CosmicLensPass.SuppressRelativity=false;}
                        return RelativityReport(director,job,label,off,on,rest);
                    },
                });
            }
            job.Steps.Enqueue(new Step{Setup=()=>{director.SetRelativity(true);},Capture=()=>"",Frames=1});
            Start(job);
        }

        /// <summary>
        /// 描き替えの照合: 静止系で描いた画面（同じ画角、描き替えなし）から、観測者の画面の中央（縦横 30%）の各画素の色を CosmicRelativity の式
        /// （光行差で静止系の向きへ、双線形で引き、ドップラー因子で色を変える）で求め、シェーダーの出力とチャンネルごとの合計で比べます。
        /// 戻り値は (R, G, B) の比（シェーダー ÷ 式）と、式の側の明るい画素の数。
        /// </summary>
        private static (double r,double g,double b,int lit) RelativityReference(CosmicHierarchyDirector director,float[] on,float[] rest){
            double tanHalf=Math.Tan(CosmicHierarchyShot.VerticalFovDegrees*Math.PI/360),restTan=director.RestTanHalf,aspect=(double)Width/Height;
            CosmicVector beta=director.AppliedBeta;
            double sr=0,sg=0,sb=0,er=0,eg=0,eb=0;int lit=0;
            float Sample(int x,int y,int c)=>rest[(Math.Clamp(y,0,Height-1)*Width+Math.Clamp(x,0,Width-1))*3+c];
            for(int y=0;y<Height;y++){
                for(int x=0;x<Width;x++){
                    if(!(Math.Abs(x+0.5-Width*0.5)<Width*0.15&&Math.Abs(y+0.5-Height*0.5)<Height*0.15)){continue;}
                    // 配列の行 0 は画面の下（CaptureShot と同じ）。
                    double nx=(x+0.5)/Width*2-1,ny=(y+0.5)/Height*2-1;
                    CosmicVector view=new CosmicVector(nx*tanHalf*aspect,ny*tanHalf,1).Normalized;
                    CosmicVector restView=-CosmicRelativity.ObserverToRest(-view,beta);
                    if(restView.Z<=1e-5){continue;}
                    double rx=restView.X/restView.Z/(restTan*aspect),ry=restView.Y/restView.Z/restTan;
                    if(Math.Abs(rx)>1||Math.Abs(ry)>1){continue;}
                    double px=(rx*0.5+0.5)*Width-0.5,py=(ry*0.5+0.5)*Height-0.5;
                    int x0=(int)Math.Floor(px),y0=(int)Math.Floor(py);double fx=px-x0,fy=py-y0;
                    double[] c=new double[3];
                    for(int k=0;k<3;k++){
                        c[k]=(Sample(x0,y0,k)*(1-fx)+Sample(x0+1,y0,k)*fx)*(1-fy)+(Sample(x0,y0+1,k)*(1-fx)+Sample(x0+1,y0+1,k)*fx)*fy;
                    }
                    (double r,double g,double b)=CosmicRelativity.Shift(c[0],c[1],c[2],CosmicRelativity.Doppler(view,beta));
                    int i=(y*Width+x)*3;
                    sr+=on[i];sg+=on[i+1];sb+=on[i+2];er+=r;eg+=g;eb+=b;
                    if(0.2126*r+0.7152*g+0.0722*b>0.01){lit++;}
                }
            }
            return (er>1e-9?sr/er:double.NaN,eg>1e-9?sg/eg:double.NaN,eb>1e-9?sb/eb:double.NaN,lit);
        }

        /// <summary>
        /// 明るさの分位: luma:&lt;u をカンマ区切り&gt;（光速に近い旅の描き替えなし、時刻は固定。終わったら描き替えを戻す）。線形の画面（ポストエフェクトの前）の輝度に場面の露出 2^EV を掛けた値の
        /// 50・90・99・99.9% の分位と最大、Bloom のしきい値（1）を超える画素の数を出します（降着円盤の眩しさを銀河の中心の明るさと比べるため）。
        /// 突入の場面は plunge-luma で同じ形に撮ります（固有時 Rs/c をカンマ区切り）。
        /// </summary>
        private static void BeginLuma(string spec){
            CosmicHierarchyDirector director=PlayingDirector();
            bool plunge=spec.StartsWith("plunge-",StringComparison.Ordinal);
            var job=new Job{Folder=LogFolder+"/Luma/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)};
            foreach(double value in (plunge?spec.Substring(7):spec).Split(',').Select(Number)){
                double position=value;
                string label=(plunge?"tau":"u")+position.ToString("00.00",CultureInfo.InvariantCulture);
                job.Steps.Enqueue(new Step{
                    Setup=()=>{
                        director.InputSuppressed=true;director.Playing=false;director.SetDrag(0,0);director.SetSimulationTime(FixedEpoch);director.SetRelativity(false);
                        if(plunge){director.SeekPlunge(position);}else{director.Seek(position);}
                    },
                    Capture=()=>{
                        float[] pixels=CosmicScaleAutomation.RenderLinear(director.RenderCamera);
                        CosmicScaleAutomation.RenderPng(director.RenderCamera,job.Folder,label);
                        double exposure=Math.Pow(2,director.State.ExposureEv);
                        var values=new List<double>(pixels.Length/3);int bloom=0;
                        for(int i=0;i<pixels.Length;i+=3){
                            double lum=(0.2126*pixels[i]+0.7152*pixels[i+1]+0.0722*pixels[i+2])*exposure;
                            if(double.IsNaN(lum)||double.IsInfinity(lum)){continue;}
                            values.Add(lum);if(lum>1){bloom++;}
                        }
                        values.Sort();
                        double Q(double q)=>values[Math.Min(values.Count-1,(int)(values.Count*q))];
                        job.Passed++;
                        return FormattableString.Invariant($"{label}: ev={director.State.ExposureEv:0.00} p50={Q(0.5):0.###} p90={Q(0.9):0.###} p99={Q(0.99):0.###} p999={Q(0.999):0.###} max={values[values.Count-1]:0.###} overBloom={bloom}");
                    },
                });
            }
            job.Steps.Enqueue(new Step{Setup=()=>{director.SetRelativity(true);},Capture=()=>"",Frames=1});
            Start(job);
        }

        private static string RelativityReport(CosmicHierarchyDirector director,Job job,string label,float[] off,float[] on,float[] rest){
            (int nonFinite,int lit,double centerLum,double centerBr,double totalLum) Measure(float[] pixels){
                int nonFinite=0,lit=0;double centerLum=0,centerR=0,centerB=0,total=0;
                for(int y=0;y<Height;y++){
                    for(int x=0;x<Width;x++){
                        int i=(y*Width+x)*3;
                        float r=pixels[i],g=pixels[i+1],b=pixels[i+2];
                        if(float.IsNaN(r+g+b)||float.IsInfinity(r+g+b)){nonFinite++;continue;}
                        double lum=0.2126*r+0.7152*g+0.0722*b;
                        total+=lum;
                        if(lum>0.01){lit++;}
                        if(Math.Abs(x+0.5-Width*0.5)<Width*0.15&&Math.Abs(y+0.5-Height*0.5)<Height*0.15){centerLum+=lum;centerR+=r;centerB+=b;}
                    }
                }
                return (nonFinite,lit,centerLum,centerR>1e-9?centerB/centerR:double.NaN,total);
            }
            var a=Measure(off);var b=Measure(on);
            double doppler=director.CenterDoppler;
            // 照合（合計の比が 0.85〜1.15）。中央に明るい画素が無ければ、照合は数えません（背景だけの一致を合格にしない）。
            var reference=RelativityReference(director,on,rest);
            bool Near(double v)=>v>0.85&&v<1.15;
            bool referenceOk=reference.lit==0||(Near(reference.r)&&Near(reference.g)&&Near(reference.b));
            bool passed=a.nonFinite==0&&b.nonFinite==0&&a.lit>0&&b.lit>0&&referenceOk;
            if(passed){job.Passed++;}else{job.Failed++;}
            string line=FormattableString.Invariant($"{label}: {(passed?"PASS":"FAIL")} beta={director.AppliedBeta.Length:0.000} shown={director.DisplayBeta:0.000} D={doppler:0.000} w/c={director.ProperSpeed/CosmicRelativity.SpeedOfLight:0.###e0} restFov={2*Math.Atan(director.RestTanHalf)*180/Math.PI:0.0}")
                +FormattableString.Invariant($" | lap1 lit={a.lit} center={a.centerLum:0.###e0} B/R={a.centerBr:0.000} total={a.totalLum:0.###e0}")
                +FormattableString.Invariant($" | lap2 lit={b.lit} center={b.centerLum:0.###e0} B/R={b.centerBr:0.000} total={b.totalLum:0.###e0} nonFinite={a.nonFinite + b.nonFinite}")
                +FormattableString.Invariant($" | shader/formula R={reference.r:0.000} G={reference.g:0.000} B={reference.b:0.000} litRef={reference.lit}");
            File.WriteAllText(job.Folder+"/"+label+".txt",line+"\n");
            return line;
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
