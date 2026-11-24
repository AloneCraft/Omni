using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.PcgWfc.VirtualObject;
using Omni.Verification;
using PcgWfc;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.PcgWfc.Dots.Editor{
    /// <summary>
    /// 見本「静的なブロックの塊から切り出して、DOTS で動かす」(VoidDebris.unity)を作り、撮影・計測するファイル要求の受け口(Tools/Invoke-PcgWfcDebris.ps1)。
    /// Temp/PcgWfcDebris/request.txt を読み、response.txt へ結果を書く。1 行目は request-id。
    /// 命令: build、open、play、stop、status、steps:手順をコンマで区切って並べる。
    /// 手順: plan:半径、cut:半径、wait:秒、shot:名前、stress。
    /// play は、別の Scene を Play 中なら断る。stop は、この見本の Play だけを止める(他の人の Play には割り込まない)。
    /// </summary>
    [InitializeOnLoad]
    public static class VoidDebrisAutomation{
        public const string DemoRoot="Assets/Omni/Experimental/Demos/VoidDebris";
        public const string ScenePath=DemoRoot+"/VoidDebris.unity";
        private const string ChunkMaterialPath="Assets/Omni/Experimental/Demos/VoidMegastructure/Materials/VoidMegastructure.mat";
        private const string DebrisMaterialPath=DemoRoot+"/Materials/VoidDebris.mat";
        private const string Request="Temp/PcgWfcDebris/request.txt";
        private const string Response="Temp/PcgWfcDebris/response.txt";
        private const string LogFolder="Logs/PcgWfc/Debris";
        private const string RequestIdHeader="request-id=";
        private const int CaptureWidth=1920,CaptureHeight=1080;
        private static readonly Color FogColor=new Color(0.63f,0.67f,0.72f);

        private static double s_Next;
        private static string s_RequestId;
        private static Job s_Job;

        private sealed class Job{
            public readonly Queue<string> Steps=new Queue<string>();
            public string Current;public double StepStart;public bool StepStarted;public string Shot;
            public string Folder;public string RequestId;
            public readonly StringBuilder Report=new StringBuilder();
        }

        static VoidDebrisAutomation(){EditorApplication.update+=Poll;}

        private static void Poll(){
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.2;
            if(s_Job!=null){PollJob();return;}
            if(!File.Exists(Request)){return;}
            string raw=File.ReadAllText(Request);
            File.Delete(Request);
            string text;
            int newline=raw.IndexOf('\n');
            if(raw.StartsWith(RequestIdHeader,StringComparison.Ordinal)&&newline>0){
                s_RequestId=raw.Substring(RequestIdHeader.Length,newline-RequestIdHeader.Length).Trim();
                text=raw.Substring(newline+1).Trim();
            }else{s_RequestId=null;text=raw.Trim();}
            try{
                switch(text){
                    case "build":Write("OK\n"+Build());return;
                    case "open":EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);Write("OK\nopened "+ScenePath);return;
                    case "play":
                        // 他の人が別の Scene を Play している最中に、割り込まない。
                        if(EditorApplication.isPlaying&&SceneManager.GetActiveScene().path!=ScenePath){throw new InvalidOperationException("別の Scene を Play 中です: "+SceneManager.GetActiveScene().path+"。割り込まないので、何もしません。");}
                        if(SceneManager.GetActiveScene().path!=ScenePath){EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);}
                        EditorApplication.isPlaying=true;Write("OK\nplay requested");return;
                    case "stop":
                        if(EditorApplication.isPlaying&&SceneManager.GetActiveScene().path!=ScenePath){throw new InvalidOperationException("この見本ではない Scene を Play 中です: "+SceneManager.GetActiveScene().path+"。止めません。");}
                        EditorApplication.isPlaying=false;Write("OK\nstop requested");return;
                    case "status":Write("OK\n"+Status());return;
                }
                if(text.StartsWith("steps:",StringComparison.Ordinal)){BeginSteps(text.Substring(6));return;}
                throw new ArgumentException("知らない命令です: "+text);
            }catch(Exception e){
                Write("ERROR\n"+e);
                Debug.LogException(e);
            }
        }

        /// <summary>見本の Scene と材料を作って保存する(あれば作り直す)。</summary>
        public static string Build(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("Play 中は作れません。");}
            Directory.CreateDirectory(Path.GetDirectoryName(DebrisMaterialPath));
            var chunkMaterial=AssetDatabase.LoadAssetAtPath<Material>(ChunkMaterialPath);
            if(chunkMaterial==null){throw new InvalidOperationException("材料がありません。先に VoidMegastructure の見本を作ってください: "+ChunkMaterialPath);}
            Shader shader=Shader.Find("Omni/PcgWfc/VoidDebrisInstanced");
            if(shader==null){throw new InvalidOperationException("シェーダー Omni/PcgWfc/VoidDebrisInstanced が見つかりません。");}
            var debrisMaterial=AssetDatabase.LoadAssetAtPath<Material>(DebrisMaterialPath);
            if(debrisMaterial==null){
                debrisMaterial=new Material(shader){name="VoidDebris"};
                AssetDatabase.CreateAsset(debrisMaterial,DebrisMaterialPath);
            }else{debrisMaterial.shader=shader;}
            debrisMaterial.SetColor("_BaseColor",new Color(0.74f,0.62f,0.42f));
            EditorUtility.SetDirty(debrisMaterial);

            // 置く場所と、静的ブロックの総数の見積もり(Scene に保存する)。
            var key=new GenerationKey(1,20261122UL);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            if(!VoxelArena.FindBalancedArena(key,4096,8,16,4096,out Vector3Int minChunk,out double fraction)){throw new InvalidOperationException("チャンクの立方体を置く場所が見つかりません。");}
            double searchSeconds=watch.Elapsed.TotalSeconds;
            watch.Restart();
            double estimate=VoxelArena.EstimateTotalBlocks(key,4096,3,9,4096);
            double estimateSeconds=watch.Elapsed.TotalSeconds;

            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var sun=new GameObject("Sun");
            Light light=sun.AddComponent<Light>();
            light.type=LightType.Directional;light.intensity=2.2f;light.color=new Color(1f,0.95f,0.86f);light.shadows=LightShadows.Soft;
            sun.transform.rotation=Quaternion.Euler(55f,-35f,0f);
            RenderSettings.sun=light;
            RenderSettings.skybox=null;
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor=new Color(0.55f,0.6f,0.68f);
            RenderSettings.ambientEquatorColor=new Color(0.42f,0.44f,0.46f);
            RenderSettings.ambientGroundColor=new Color(0.16f,0.16f,0.17f);
            RenderSettings.fog=true;RenderSettings.fogMode=FogMode.Exponential;RenderSettings.fogDensity=0.00022f;RenderSettings.fogColor=FogColor;

            var cameraObject=new GameObject("Main Camera"){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=FogColor;
            camera.nearClipPlane=0.3f;camera.farClipPlane=20000f;camera.fieldOfView=60f;
            OmniVerificationFlyCamera.GetOrAdd(camera);

            var root=new GameObject("Void Debris");
            root.AddComponent<OmniVirtualShadowsSceneSwitch>();
            var megastructure=root.AddComponent<VoidMegastructure>();
            megastructure.Material=chunkMaterial;megastructure.ViewCamera=camera;
            var arena=root.AddComponent<VoxelArena>();
            arena.Material=chunkMaterial;arena.MinChunk=minChunk;arena.ChunkCounts=new Vector3Int(16,16,16);arena.EstimatedTotalBlocks=estimate;
            var demo=root.AddComponent<DebrisDemo>();
            demo.Arena=arena;demo.DebrisMaterial=debrisMaterial;demo.Megastructure=megastructure;

            // カメラの最初の位置: 立方体を、外から斜めに見下ろす。
            double regionSize=4096.0/(1<<4);
            Vector3 cubeMin=new Vector3((float)(minChunk.x*16.0),(float)(minChunk.y*16.0),(float)(minChunk.z*16.0));
            Vector3 cubeCenter=cubeMin+Vector3.one*(float)(regionSize*0.5);
            cameraObject.transform.SetPositionAndRotation(cubeCenter+new Vector3(-1f,0.55f,-1f).normalized*420f,Quaternion.LookRotation(new Vector3(1f,-0.55f,1f)));

            EditorSceneManager.SaveScene(scene,ScenePath);
            AssetDatabase.SaveAssets();
            return string.Format(CultureInfo.InvariantCulture,"saved {0} minChunk={1} fill={2:0.00} estimatedTotalStaticBlocks={3:0} search={4:0.0}s estimate={5:0.0}s",ScenePath,minChunk,fraction,estimate,searchSeconds,estimateSeconds);
        }

        private static DebrisDemo FindDemo()=>UnityEngine.Object.FindAnyObjectByType<DebrisDemo>();

        private static string Status(){
            if(!EditorApplication.isPlaying){return "playing=False scene="+SceneManager.GetActiveScene().path;}
            DebrisDemo demo=FindDemo();
            if(demo==null){return "playing=True demo=-";}
            Camera camera=Camera.main;
            return "playing=True "+demo.StatusLine()+" camera="+(camera!=null?camera.transform.position.ToString("F1"):"-");
        }

        private static void BeginSteps(string list){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ実行できます(play を先に実行してください)。");}
            if(FindDemo()==null){throw new InvalidOperationException("DebrisDemo がありません。");}
            var job=new Job{Folder=LogFolder+"/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture),RequestId=s_RequestId};
            foreach(string step in list.Split(',')){
                string trimmed=step.Trim();
                if(trimmed.Length>0){job.Steps.Enqueue(trimmed);}
            }
            if(job.Steps.Count==0){throw new ArgumentException("手順がありません。");}
            Directory.CreateDirectory(job.Folder);
            s_Job=job;
        }

        private static float Arg(string step){
            int colon=step.IndexOf(':');
            return colon>0?float.Parse(step.Substring(colon+1),NumberStyles.Float,CultureInfo.InvariantCulture):0f;
        }

        /// <summary>Profiler に残った最後の数十フレームの、主スレッドの GC 確保(バイト)を、呼び出しの経路ごとの自分の分(子を除く)で集計して上位を出す。</summary>
        private static string GcProfileReport(){
            int last=UnityEditorInternal.ProfilerDriver.lastFrameIndex;int first=System.Math.Max(UnityEditorInternal.ProfilerDriver.firstFrameIndex,last-59);
            var self=new Dictionary<string,double>();int frames=0;double total=0;s_AllocCalls.Clear();
            var children=new List<int>();
            for(int frame=first;frame<=last;frame++){
                using(var view=UnityEditorInternal.ProfilerDriver.GetHierarchyFrameDataView(frame,0,UnityEditor.Profiling.HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName,UnityEditor.Profiling.HierarchyFrameDataView.columnGcMemory,false)){
                    if(view==null||!view.valid){continue;}
                    frames++;
                    Walk(view,view.GetRootItemID(),"",self,children);
                    total+=view.GetItemColumnDataAsSingle(view.GetRootItemID(),UnityEditor.Profiling.HierarchyFrameDataView.columnGcMemory);
                }
            }
            var sb=new StringBuilder();
            sb.AppendLine(FormattableString.Invariant($"gcprofile: frames={frames} 1フレームの確保(平均)={total/System.Math.Max(1,frames):F0} バイト(Editor 全体を含む)"));
            double calls=0;foreach(var pair in s_AllocCalls){calls+=pair.Value;}
            sb.AppendLine(FormattableString.Invariant($"gcprofile: 1フレームの確保の回数(平均)={calls/System.Math.Max(1,frames):F0} 回"));
            var byCalls=new List<KeyValuePair<string,double>>(s_AllocCalls);
            byCalls.Sort((a,b)=>b.Value.CompareTo(a.Value));
            for(int i=0;i<byCalls.Count&&i<25;i++){sb.AppendLine(FormattableString.Invariant($"  {byCalls[i].Value/System.Math.Max(1,frames):F1} 回/frame  {byCalls[i].Key}"));}
            var list=new List<KeyValuePair<string,double>>(self);
            list.Sort((a,b)=>b.Value.CompareTo(a.Value));
            for(int i=0;i<list.Count&&i<25;i++){sb.AppendLine(FormattableString.Invariant($"  {list[i].Value/System.Math.Max(1,frames):F0} B/frame  {list[i].Key}"));}
            return sb.ToString();
        }

        private static readonly Dictionary<string,double> s_AllocCalls=new Dictionary<string,double>();

        private static void Walk(UnityEditor.Profiling.HierarchyFrameDataView view,int id,string path,Dictionary<string,double> self,List<int> scratch){
            string name=view.GetItemName(id);string here=path.Length==0?name:path+" > "+name;
            double total=view.GetItemColumnDataAsSingle(id,UnityEditor.Profiling.HierarchyFrameDataView.columnGcMemory);
            var kids=new List<int>();view.GetItemChildren(id,kids);
            double kidsSum=0;foreach(int kid in kids){kidsSum+=view.GetItemColumnDataAsSingle(kid,UnityEditor.Profiling.HierarchyFrameDataView.columnGcMemory);}
            double own=total-kidsSum;
            if(own>0.5){self.TryGetValue(here,out double old);self[here]=old+own;}
            if(name=="GC.Alloc"){double calls=view.GetItemColumnDataAsSingle(id,UnityEditor.Profiling.HierarchyFrameDataView.columnCalls);s_AllocCalls.TryGetValue(path,out double oldCalls);s_AllocCalls[path]=oldCalls+calls;}
            foreach(int kid in kids){Walk(view,kid,here,self,scratch);}
        }

        private static string GcStackReport(string pathFilter){
            int last=UnityEditorInternal.ProfilerDriver.lastFrameIndex;int first=System.Math.Max(UnityEditorInternal.ProfilerDriver.firstFrameIndex,last-19);
            var tally=new Dictionary<string,int>();int frames=0;int unresolved=0;var addrs=new List<ulong>();var stack=new List<int>();
            for(int frame=first;frame<=last;frame++){
                using(var view=UnityEditorInternal.ProfilerDriver.GetHierarchyFrameDataView(frame,0,UnityEditor.Profiling.HierarchyFrameDataView.ViewModes.Default,UnityEditor.Profiling.HierarchyFrameDataView.columnGcMemory,false)){
                    if(view==null||!view.valid){continue;}
                    frames++;
                    stack.Clear();stack.Add(view.GetRootItemID());
                    var order=new List<int>();var kids=new List<int>();
                    while(stack.Count>0){
                        int id=stack[stack.Count-1];stack.RemoveAt(stack.Count-1);
                        string path=view.GetItemPath(id);
                        if(view.GetItemName(id)=="GC.Alloc"&&path.Contains(pathFilter)){
                            addrs.Clear();view.GetItemCallstack(id,addrs);
                            if(addrs.Count==0){unresolved++;}else{
                                var parts=new List<string>();
                                for(int i=0;i<addrs.Count&&parts.Count<6;i++){string name=view.ResolveMethodInfo(addrs[i]).methodName;if(!string.IsNullOrEmpty(name)){parts.Add(name);}}
                                string key=string.Join(" <- ",parts);tally.TryGetValue(key,out int old);tally[key]=old+1;
                            }
                        }
                        kids.Clear();view.GetItemChildren(id,kids);stack.AddRange(kids);
                    }
                }
            }
            var sb=new StringBuilder();sb.AppendLine(FormattableString.Invariant($"gcstack: frames={frames} 呼び出し履歴なし={unresolved}"));
            var list=new List<KeyValuePair<string,int>>(tally);list.Sort((a,b)=>b.Value.CompareTo(a.Value));
            for(int i=0;i<list.Count&&i<15;i++){sb.AppendLine(FormattableString.Invariant($"  {(double)list[i].Value/System.Math.Max(1,frames):F1} 回/frame  {list[i].Key}"));}
            return sb.ToString();
        }

        private static void PollJob(){
            Job job=s_Job;
            try{
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("手順の途中で Play が終了しました。");}
                DebrisDemo demo=FindDemo();
                if(demo==null){throw new InvalidOperationException("DebrisDemo がありません。");}
                double now=EditorApplication.timeSinceStartup;
                if(job.Current==null){
                    if(job.Steps.Count==0){s_Job=null;Write("OK\n"+job.Report+"folder="+Path.GetFullPath(job.Folder),job.RequestId);return;}
                    job.Current=job.Steps.Dequeue();job.StepStart=now;job.StepStarted=false;
                }
                string step=job.Current;
                if(step.StartsWith("gcstack:",StringComparison.Ordinal)){
                    // 検証用: 経路の名前に含まれる文字列を持つ GC.Alloc の、確保時の呼び出し履歴を集計する。gcstack:<秒>、経路は gcstackfilter で指定した文字列。
                    if(!job.StepStarted){
                        UnityEditorInternal.ProfilerDriver.ClearAllFrames();
                        UnityEngine.Profiling.Profiler.enableAllocationCallstacks=true;
                        UnityEngine.Profiling.Profiler.enabled=true;UnityEditorInternal.ProfilerDriver.enabled=true;
                        job.StepStarted=true;job.StepStart=now;return;
                    }
                    if(now-job.StepStart<Arg(step)){return;}
                    UnityEngine.Profiling.Profiler.enabled=false;UnityEditorInternal.ProfilerDriver.enabled=false;UnityEngine.Profiling.Profiler.enableAllocationCallstacks=false;
                    job.Report.Append(GcStackReport("RendererTraversal"));
                    job.Current=null;return;
                }
                if(step.StartsWith("gcprofile:",StringComparison.Ordinal)){
                    // 検証用: 主スレッドの GC 確保を、Profiler の階層から名前別に出す。gcprofile:<秒>。
                    if(!job.StepStarted){
                        UnityEditorInternal.ProfilerDriver.ClearAllFrames();
                        UnityEngine.Profiling.Profiler.enabled=true;UnityEditorInternal.ProfilerDriver.enabled=true;
                        job.StepStarted=true;job.StepStart=now;return;
                    }
                    if(now-job.StepStart<Arg(step)){return;}
                    UnityEngine.Profiling.Profiler.enabled=false;UnityEditorInternal.ProfilerDriver.enabled=false;
                    job.Report.Append(GcProfileReport());
                    job.Current=null;return;
                }
                if(step.StartsWith("viewpoint:",StringComparison.Ordinal)){
                    // 検証用: Scene View の視点。viewpoint:0 が客観、viewpoint:1 が主観。
                    string state=Omni.Editor.Diagnostics.OmniSceneViewVerification.ConfigureRadialModeForVerification(Arg(step)>0.5f);
                    job.Report.AppendLine("viewpoint="+state);
                    job.Current=null;return;
                }
                if(step.StartsWith("sceneshot:",StringComparison.Ordinal)){
                    // 検証用: Scene View だけを PNG に撮る(画面全体の撮影は他のウィンドウが写り込む)。
                    if(!job.StepStarted){
                        string path=Path.GetFullPath(Path.Combine(job.Folder,step.Substring(10)+".png"));
                        job.StepStarted=true;job.StepStart=now;job.Shot=null;
                        Omni.Editor.Diagnostics.OmniSceneViewCapture.Begin(path,(ok,message)=>job.Shot=(ok?"ok ":"failed ")+message+" png="+path);
                        return;
                    }
                    if(job.Shot==null&&now-job.StepStart<30){return;}
                    job.Report.AppendLine("sceneshot: "+(job.Shot??"timeout"));
                    job.Current=null;return;
                }
                if(step.StartsWith("shadows:",StringComparison.Ordinal)){
                    demo.SetCastShadows(Arg(step)>0.5f);
                    job.Report.AppendLine("castShadows="+demo.CastShadows);
                    job.Current=null;return;
                }
                if(step.StartsWith("sunbias:",StringComparison.Ordinal)){
                    // 検証用: 太陽の影の bias を変えて、影の縞(acne)が消えるかを見る。sunbias:<bias>、法線の bias は bias の 4 倍。
                    Light sun=UnityEngine.Object.FindFirstObjectByType<Light>();
                    float bias=Arg(step);
                    if(sun!=null){sun.shadowBias=bias;sun.shadowNormalBias=bias*4f;}
                    job.Report.AppendLine(FormattableString.Invariant($"sun shadowBias={bias} normalBias={bias*4f}"));
                    job.Current=null;return;
                }
                if(step.StartsWith("greedy:",StringComparison.Ordinal)){
                    bool greedy=Arg(step)>0.5f;
                    demo.Arena.UseGreedyMesher=greedy;
                    demo.SetGreedyMesher(greedy);
                    job.Report.AppendLine("greedyMesher="+greedy);
                    job.Current=null;return;
                }
                if(step.StartsWith("lod:",StringComparison.Ordinal)){
                    demo.Arena.LodEnabled=Arg(step)>0.5f;
                    int changed=demo.Arena.UpdateLevelsFromCamera();
                    job.Report.AppendLine("lodEnabled="+demo.Arena.LodEnabled+" levelsChanged="+changed);
                    job.Current=null;return;
                }
                if(step.StartsWith("far:",StringComparison.Ordinal)){
                    double meters=System.Math.Pow(10.0,Arg(step));
                    demo.Arena.TranslateLogical(new Unity.Mathematics.double3(meters,0,0));
                    job.Report.AppendLine(FormattableString.Invariant($"far: 塊を Logical で +X へ {meters:E2} m 動かした"));
                    job.Current=null;return;
                }
                if(step=="vertices"){
                    VoxelArena a=demo.Arena;
                    int[] levels=a.LevelCounts();
                    job.Report.AppendLine(FormattableString.Invariant($"vertices: current={a.TotalVertexCount} greedyLevel0={a.GreedyVertexCount()} dirty={a.DirtyCount} chunks={a.ChunkTotal} levels=[{string.Join(",",levels)}] viewer={a.ViewerSource}"));
                    job.Current=null;return;
                }
                if(step.StartsWith("radialpass:",StringComparison.Ordinal)){
                    demo.SetRadialPass(Arg(step)>0.5f);
                    job.Report.AppendLine("radialPass="+demo.RadialPass);
                    job.Current=null;return;
                }
                if(step.StartsWith("plan:",StringComparison.Ordinal)){
                    float radius=Arg(step);
                    float3Text(job,"plan",demo.PlanCenter(radius),radius);
                    job.Current=null;return;
                }
                if(step.StartsWith("cut:",StringComparison.Ordinal)){
                    DebrisLaunchStats s=demo.LaunchCut(Arg(step));
                    job.Report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "cut r={0}: blocks={1} landing={2} remove={3:0.0}ms physics={4:0.0}ms plan={5:0.0}ms landingQuery={6:0.0}ms entities={7:0.0}ms total={8:0.0}ms failure={9} {10}",
                        s.Radius,s.Blocks,s.Landing,s.RemoveMilliseconds,s.PhysicsMilliseconds,s.PlanMilliseconds,s.LandingMilliseconds,s.EntityMilliseconds,s.TotalMilliseconds,s.Failure??"-",Status()));
                    job.Current=null;return;
                }
                if(step.StartsWith("wait:",StringComparison.Ordinal)){
                    if(now-job.StepStart<Arg(step)){return;}
                    job.Report.AppendLine("wait "+Arg(step).ToString(CultureInfo.InvariantCulture)+"s: "+Status());
                    job.Current=null;return;
                }
                if(step.StartsWith("snap:",StringComparison.Ordinal)){
                    // 飛んでいる途中を撮るため、カメラを動かさず、待たず、すぐ撮る。
                    string name=step.Substring(5);
                    Camera camera=Camera.main;
                    if(camera==null){throw new InvalidOperationException("Main Camera がありません。");}
                    string png=RenderPng(camera,job.Folder,name,out double covered,demo.DrawForCapture);
                    job.Report.AppendLine(FormattableString.Invariant($"{name}: snap covered={covered:P1} {Status()} {demo.SampleText(camera)} {demo.RenderText()} {ShaderMessages(demo)} png={png}"));
                    job.Current=null;return;
                }
                if(step.StartsWith("overview:",StringComparison.Ordinal)){
                    string name=step.Substring(9);
                    Camera camera=Camera.main;
                    if(camera==null){throw new InvalidOperationException("Main Camera がありません。");}
                    if(!job.StepStarted){PlaceOverview(camera,demo);job.StepStarted=true;job.StepStart=now;return;}
                    bool settled=demo.Arena.DirtyCount==0&&now-job.StepStart>=1.0;
                    if(!settled&&now-job.StepStart<30){return;}
                    string png=RenderPng(camera,job.Folder,name,out double covered,demo.DrawForCapture);
                    job.Report.AppendLine(FormattableString.Invariant($"{name}: settled={settled} covered={covered:P1} {Status()} png={png}"));
                    job.Current=null;return;
                }
                if(step.StartsWith("shot:",StringComparison.Ordinal)){
                    string name=step.Substring(5);
                    Camera camera=Camera.main;
                    if(camera==null){throw new InvalidOperationException("Main Camera がありません。");}
                    if(!job.StepStarted){Place(camera,demo);job.StepStarted=true;job.StepStart=now;return;}
                    // 作り直しを待つチャンクが無くなり、1 秒たってから撮る(最大 30 秒)。
                    bool settled=demo.Arena.DirtyCount==0&&now-job.StepStart>=1.0;
                    if(!settled&&now-job.StepStart<30){return;}
                    string png=RenderPng(camera,job.Folder,name,out double covered,demo.DrawForCapture);
                    job.Report.AppendLine(FormattableString.Invariant($"{name}: settled={settled} covered={covered:P1} {Status()} png={png}"));
                    job.Current=null;return;
                }
                if(step=="stress"){
                    if(!job.StepStarted){demo.BeginStress();job.StepStarted=true;job.StepStart=now;return;}
                    if(demo.IsStressRunning&&now-job.StepStart<1800){return;}
                    DebrisStressReport report=demo.StressReport;
                    job.Report.AppendLine(FormattableString.Invariant($"stress baseline: frameP50={report.baselineFrameP50Ms:0.0}ms frameP95={report.baselineFrameP95Ms:0.0}ms"));
                    job.Report.AppendLine("stress: stages="+report.stages.Count+" limit60Blocks="+report.limit60Blocks+" limit30Blocks="+report.limit30Blocks+" stop="+report.stopReason+" file="+demo.StressReportPath);
                    foreach(DebrisStressStage g in report.stages){
                        job.Report.AppendLine(FormattableString.Invariant($"  r={g.radius} blocks={g.blocks} peak={g.peakActive} plan={g.planMs:0}ms frameP50={g.frameP50Ms:0.0} extraP50={g.extraP50Ms:0.0} p95={g.frameP95Ms:0.0} max={g.frameMaxMs:0.0} job={g.jobP50Ms:0.00}/{g.jobP95Ms:0.00} upload={g.uploadP50Ms:0.00}/{g.uploadP95Ms:0.00} gcAllocCalls/frame={g.gcAllocatedBytesPerFrame}(max {g.gcAllocatedBytesMax}) heapDelta/frame={g.gcBytesPerFrame}B landed={g.landed} dropped={g.dropped}(range={g.droppedOutOfRange},space={g.droppedNoSpace})"));
                    }
                    job.Current=null;return;
                }
                throw new ArgumentException("知らない手順です: "+step);
            }catch(Exception e){
                s_Job=null;
                Write("ERROR\n"+job.Report+"\n"+e,job.RequestId);Debug.LogException(e);
            }
        }

        private static string ShaderMessages(DebrisDemo demo){
            Shader shader=Shader.Find("Omni/PcgWfc/VoidDebrisInstanced");
            if(shader==null){return "shaderMessages=shader-not-found";}
            int count=ShaderUtil.GetShaderMessageCount(shader);
            var text=new StringBuilder("shaderMessages="+count);
            ShaderMessage[] messages=ShaderUtil.GetShaderMessages(shader);
            for(int i=0;i<messages.Length&&i<4;i++){text.Append(" [").Append(messages[i].severity).Append(": ").Append(messages[i].message.Replace("\n"," ")).Append(']');}
            return text.ToString();
        }

        private static void float3Text(Job job,string label,Unity.Mathematics.float3 center,float radius){
            job.Report.AppendLine(FormattableString.Invariant($"{label} r={radius} center=({center.x:0.0},{center.y:0.0},{center.z:0.0})"));
        }

        /// <summary>カメラを、チャンクの立方体全体が見える、決まった位置に置く。</summary>
        private static void PlaceOverview(Camera camera,DebrisDemo demo){
            var fly=camera.GetComponent<OmniVerificationFlyCamera>();
            if(fly!=null){fly.enabled=false;}
            Bounds bounds=demo.Arena.WorldBounds;
            Vector3 direction=new Vector3(-0.6f,0.45f,-0.7f).normalized;
            camera.transform.SetPositionAndRotation(bounds.center+direction*bounds.size.magnitude*1.15f,Quaternion.LookRotation(-direction,Vector3.up));
        }

        /// <summary>カメラを、切り出しの中心のまわりの決まった位置に置く(中心から、決まった向きへ、半径の 3 倍だけ離れる)。</summary>
        private static void Place(Camera camera,DebrisDemo demo){
            var fly=camera.GetComponent<OmniVerificationFlyCamera>();
            if(fly!=null){fly.enabled=false;}
            Vector3 center=(Vector3)demo.FocusCenter;
            float radius=Mathf.Max(4f,demo.FocusRadius);
            Vector3 direction=new Vector3(-0.55f,0.35f,-0.75f).normalized;
            float distance=Mathf.Max(30f,radius*3.2f);
            Vector3 target=center+Vector3.up*radius*0.6f;
            camera.transform.SetPositionAndRotation(target+direction*distance,Quaternion.LookRotation(-direction,Vector3.up));
        }

        /// <summary>カメラを 1920x1080 の Half の RenderTexture へ描き、sRGB の 8 bit に直して PNG で保存する。</summary>
        private static string RenderPng(Camera camera,string folder,string label,out double covered,Action beforeRender=null){
            var target=new RenderTexture(CaptureWidth,CaptureHeight,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="PcgWfcDebrisCapture"};
            RenderTexture previous=camera.targetTexture;
            try{
                camera.targetTexture=target;beforeRender?.Invoke();camera.Render();
                RenderTexture active=RenderTexture.active;RenderTexture.active=target;
                var linear=new Texture2D(CaptureWidth,CaptureHeight,TextureFormat.RGBAHalf,false,true);
                linear.ReadPixels(new Rect(0,0,CaptureWidth,CaptureHeight),0,0);linear.Apply();
                RenderTexture.active=active;
                Color[] pixels=linear.GetPixels();
                Color fog=FogColor;int differ=0;
                for(int i=0;i<pixels.Length;i++){
                    Color c=pixels[i];
                    var srgb=new Color(Mathf.LinearToGammaSpace(Mathf.Clamp01(c.r)),Mathf.LinearToGammaSpace(Mathf.Clamp01(c.g)),Mathf.LinearToGammaSpace(Mathf.Clamp01(c.b)),1);
                    if(Mathf.Abs(srgb.r-fog.r)+Mathf.Abs(srgb.g-fog.g)+Mathf.Abs(srgb.b-fog.b)>0.03f){differ++;}
                    pixels[i]=srgb;
                }
                covered=differ/(double)pixels.Length;
                var image=new Texture2D(CaptureWidth,CaptureHeight,TextureFormat.RGB24,false);
                image.SetPixels(pixels);image.Apply();
                Directory.CreateDirectory(folder);
                string path=Path.GetFullPath(folder+"/"+label+".png");
                File.WriteAllBytes(path,image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(linear);
                return path;
            }finally{camera.targetTexture=previous;target.Release();UnityEngine.Object.DestroyImmediate(target);}
        }

        private static void Write(string body)=>Write(body,s_RequestId);

        private static void Write(string body,string requestId){
            Directory.CreateDirectory(Path.GetDirectoryName(Response));
            string header=requestId!=null?RequestIdHeader+requestId+"\n":"";
            string temporary=Response+".tmp";
            File.WriteAllText(temporary,header+body,new UTF8Encoding(false));
            if(File.Exists(Response)){File.Delete(Response);}
            File.Move(temporary,Response);
        }
    }
}
