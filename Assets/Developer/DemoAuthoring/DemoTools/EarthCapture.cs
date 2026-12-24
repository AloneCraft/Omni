using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.Earth.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Earth.Editor{
    /// <summary>
    /// Earth.unity を Edit Mode で開き、決めた姿勢ごとに地表の組み立てが落ち着くまで待って、カメラの画像を撮る(batchmode の確認用)。
    /// 入口: -executeMethod Omni.Earth.Editor.EarthCapture.RunCommandLine。
    /// 引数: -earthOut &lt;フォルダー&gt;、-earthSize 1280x720、-earthSun &lt;緯度,経度&gt;、
    /// -earthPoses "名前=緯度,経度,高度km,向き,俯角;..."(省くと全球の 4 方向と北極)、-earthClouds None|Shell|Volume|Auto、-earthSkyDebug &lt;番号&gt;。
    /// 結果: &lt;フォルダー&gt;/&lt;名前&gt;.png と report.txt。終了コード 0 = 全部撮った、1 = 失敗、2 = 落ち着かない姿勢があった(観測が無効)。
    /// </summary>
    public static class EarthCapture{
        private struct Pose{public string Name;public double Latitude,Longitude,AltitudeMeters,Heading,Pitch;}

        private const double PoseTimeoutSeconds=180,StartTimeoutSeconds=120;
        private const int StableTicks=20;
        /// <summary>姿勢ごとに最低限待つ秒数(地表の組み立てが進む前に「落ち着いた」と取り違えないため。1.5 秒で作りかけの区画のまま撮ったことがある)。</summary>
        private const double MinimumPoseSeconds=5;

        private static readonly List<Pose> poses=new List<Pose>();
        private static readonly StringBuilder report=new StringBuilder();
        private static string output;
        private static int width=1280,height=720;
        private static int index,stable,lastDrawn=-1;
        private static double poseStart,runStart;
        private static bool unsettled,started,needNext;
        private static EarthSurfaceSetup setup;
        private static EarthOrbitCamera orbit;
        private static EarthGroundScatter[] scatters;
        private static Camera camera;
        private static RenderTexture target;

        private const string ActiveKey="EarthCapture.Active",OutputKey="EarthCapture.Output",SizeKey="EarthCapture.Size",PosesKey="EarthCapture.Poses",
            SunKey="EarthCapture.Sun",DebugKey="EarthCapture.SkyDebug",IndexKey="EarthCapture.Index",UnsettledKey="EarthCapture.Unsettled",
            CloudsKey="EarthCapture.Clouds",PlayKey="EarthCapture.Play",InEditorKey="EarthCapture.InEditor",ReopenKey="EarthCapture.Reopen";

        /// <summary>
        /// 開いている Editor で撮る(Tools/Invoke-OmniOpenEditorCommand.ps1 の capture-earth)。引数は RunCommandLine と同じ意味。
        /// 終わっても Unity を終了せず、Play を抜けて、前に開いていた Scene を開き直す。終わったかは report.txt の exit= の行で分かる。
        /// 保存していない Scene があれば始めない(Earth.unity を開くと閉じてしまうため)。
        /// </summary>
        public static string StartInEditor(string outputFolder,string posesText,string sunText,string cloudsText,bool play){
            if(SessionState.GetBool(ActiveKey,false)){throw new InvalidOperationException("前の撮影が終わっていません。");}
            if(EditorApplication.isPlayingOrWillChangePlaymode){throw new InvalidOperationException("Play 中は始めません。");}
            var previous=new List<string>();
            for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++){
                var scene=UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if(scene.isDirty){throw new InvalidOperationException("保存していない Scene があるので始めません: "+scene.path);}
                if(!string.IsNullOrEmpty(scene.path)){previous.Add(scene.path);}
            }
            if(File.Exists(Path.Combine(outputFolder,"report.txt"))){File.Delete(Path.Combine(outputFolder,"report.txt"));}
            SessionState.SetString(OutputKey,outputFolder);
            SessionState.SetString(SizeKey,"");
            SessionState.SetString(PosesKey,posesText??"");
            SessionState.SetString(SunKey,sunText??"");
            SessionState.SetString(DebugKey,"");
            SessionState.SetString(CloudsKey,cloudsText??"");
            SessionState.SetBool(PlayKey,play);
            SessionState.SetInt(IndexKey,-1);
            SessionState.SetBool(UnsettledKey,false);
            SessionState.SetBool(InEditorKey,true);
            SessionState.SetString(ReopenKey,string.Join("|",previous));
            SessionState.SetBool(ActiveKey,true);
            Resume();
            return "started "+outputFolder+" (reopen after: "+string.Join(",",previous)+")";
        }

        // 終える。batchmode では Unity を終了し、Editor で撮っていれば Play を抜けて前の Scene を開き直す。
        private static void End(int code){
            if(!SessionState.GetBool(InEditorKey,false)){EditorApplication.Exit(code);return;}
            SessionState.SetBool(InEditorKey,false);
            if(EditorApplication.isPlaying){EditorApplication.isPlaying=false;return;}// 抜けた後に OnPlayModeChanged が開き直す
            Reopen();
        }

        [InitializeOnLoadMethod]
        private static void WatchPlayMode(){
            EditorApplication.playModeStateChanged-=OnPlayModeChanged;
            EditorApplication.playModeStateChanged+=OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change){
            if(change==PlayModeStateChange.EnteredEditMode&&!SessionState.GetBool(ActiveKey,false)&&!SessionState.GetBool(InEditorKey,false)){Reopen();}
        }

        private static void Reopen(){
            string text=SessionState.GetString(ReopenKey,"");
            SessionState.SetString(ReopenKey,"");
            if(string.IsNullOrEmpty(text)){return;}
            string[] paths=text.Split('|');
            for(int i=0;i<paths.Length;i++){EditorSceneManager.OpenScene(paths[i],i==0?OpenSceneMode.Single:OpenSceneMode.Additive);}
        }

        public static void RunCommandLine(){
            try{
                // スクリプトの読み直し(Scene を開いた後に起きることがある)で static の状態は消えるので、依頼は SessionState に置く。
                SessionState.SetString(OutputKey,Argument("-earthOut")??"TestResults/Earth/edit/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture));
                SessionState.SetString(SizeKey,Argument("-earthSize")??"");
                SessionState.SetString(PosesKey,Argument("-earthPoses")??"");
                SessionState.SetString(SunKey,Argument("-earthSun")??"");
                SessionState.SetString(DebugKey,Argument("-earthSkyDebug")??"");
                SessionState.SetString(CloudsKey,Argument("-earthClouds")??"");
                SessionState.SetBool(PlayKey,HasArgument("-earthPlay"));
                SessionState.SetInt(IndexKey,-1);
                SessionState.SetBool(UnsettledKey,false);
                SessionState.SetBool(ActiveKey,true);
                Resume();
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>依頼が残っていれば、撮影を始める・続ける(スクリプトの読み直しの後にも呼ばれる)。</summary>
        [InitializeOnLoadMethod]
        private static void Resume(){
            if(!SessionState.GetBool(ActiveKey,false)){return;}
            try{
                output=SessionState.GetString(OutputKey,"");
                string size=SessionState.GetString(SizeKey,"");
                if(!string.IsNullOrEmpty(size)){
                    string[] parts=size.Split('x');
                    if(parts.Length!=2||!int.TryParse(parts[0],out width)||!int.TryParse(parts[1],out height)){throw new ArgumentException("-earthSize は 1280x720 の形で指定します。");}
                }
                ParsePoses(SessionState.GetString(PosesKey,""));
                Directory.CreateDirectory(output);
                // 途中まで撮っていれば、次の姿勢から続ける(Next が index を 1 つ進める)。
                // 保存してあるのは「取りかかった姿勢の番号 + 1」。その姿勢を最初からやり直す。
                index=Math.Max(-1,SessionState.GetInt(IndexKey,-1)-2);
                needNext=true;
                unsettled=SessionState.GetBool(UnsettledKey,false);
                setup=null;orbit=null;scatters=null;camera=null;target=null;started=false;
                runStart=EditorApplication.timeSinceStartup;
                EditorApplication.update-=Tick;
                EditorApplication.update+=Tick;
            }catch(Exception error){
                Debug.LogException(error);
                SessionState.SetBool(ActiveKey,false);
                End(1);
            }
        }

        // Scene を開き、太陽を置く。スクリプトの読み直しが落ち着いてから行う(RunCommandLine の中で開くと、直後の読み直しで進行が消える)。
        private static void Begin(){
            bool play=SessionState.GetBool(PlayKey,false);
            // Play へ切り替えている途中は待つ(Scene を開き直さない)。
            if(play&&EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isPlaying){return;}
            // Play Mode で撮る(-earthPlay): Edit Mode で Scene を開いて BRG の sidecar を用意してから Play に入り、入った後に続きを行う。
            // Play に入るときのスクリプトの読み直しで static の状態は消えるが、依頼は SessionState にあるので Resume から続く。
            if(play&&!EditorApplication.isPlaying){
                if(EditorSceneManager.GetActiveScene().path!=EarthSceneBuilder.ScenePath){EditorSceneManager.OpenScene(EarthSceneBuilder.ScenePath,OpenSceneMode.Single);}
                Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                EditorApplication.isPlaying=true;
                return;
            }
            if(!play&&EditorSceneManager.GetActiveScene().path!=EarthSceneBuilder.ScenePath){EditorSceneManager.OpenScene(EarthSceneBuilder.ScenePath,OpenSceneMode.Single);}
            if(play){report.Append("mode Play\n");}
            string sun=SessionState.GetString(SunKey,"");
            if(!string.IsNullOrEmpty(sun)){
                double[] v=Numbers(sun,2);
                Light light=FindSun();
                if(light==null){throw new InvalidOperationException("太陽の Light がありません。");}
                EarthSceneBuilder.SetSunDirection(light,v[0],v[1]);
            }
            // 診断の表示(EarthSky.shader の _EarthSkyDebug)。省くと通常の表示。
            string debug=SessionState.GetString(DebugKey,"");
            float debugValue=0;
            if(!string.IsNullOrEmpty(debug)&&!float.TryParse(debug,NumberStyles.Float,CultureInfo.InvariantCulture,out debugValue)){throw new ArgumentException("-earthSkyDebug は数値で指定します。");}
            Shader.SetGlobalFloat("_EarthSkyDebug",debugValue);
            // 雲の描き方(None / Shell / Volume)。省くと Scene の設定のまま。
            string clouds=SessionState.GetString(CloudsKey,"");
            if(!string.IsNullOrEmpty(clouds)){
                if(!Enum.TryParse(clouds,true,out EarthCloudMode mode)){throw new ArgumentException("-earthClouds は None / Shell / Volume / Auto で指定します: "+clouds);}
                var sky=UnityEngine.Object.FindAnyObjectByType<EarthSkyRenderer>();
                if(sky==null){throw new InvalidOperationException("Earth.unity に大気の部品がありません。");}
                sky.CloudMode=mode;
            }
            // 点滅の原因を切り分ける実験用の旗(Temp/EarthCaptureFlags.txt の行。valleyhaze=off / trees=off / rocks=off)。ファイルが無ければ何もしない。
            ApplyExperimentFlags();
            // 岩の区画は実行時に作って Scene BRG に登録する。登録した Renderer を描くには材質の sidecar が要るので、Scene を開いた直後に同期で用意する。
            if(!play){report.Append("brg ").Append(Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation()).Append('\n');}
            else{report.Append("brg state=").Append(Omni.BatchRendering.RadialSceneBatchRendererService.BackendState).Append(" residents=").Append(Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount).Append('\n');}
            started=true;
        }

        private static bool aimSun;
        private static double aimSunBelowDegrees,aimSunSweepDegrees;

        // 太陽の向き(地球の座標)から、緯度経度の場所での方位(北から東回り)と俯角(上が正)を求める。
        private static void SunAim(double latitudeDegrees,double longitudeDegrees,out double heading,out double pitch){
            Vector4 sun=Shader.GetGlobalVector("_EarthAtmSun");
            double la=latitudeDegrees*Math.PI/180.0,lo=longitudeDegrees*Math.PI/180.0;
            double ux=Math.Cos(la)*Math.Cos(lo),uy=Math.Sin(la),uz=Math.Cos(la)*Math.Sin(lo);
            double ex=-Math.Sin(lo),ey=0,ez=Math.Cos(lo);
            double nx=-Math.Sin(la)*Math.Cos(lo),ny=Math.Cos(la),nz=-Math.Sin(la)*Math.Sin(lo);
            double e=sun.x*ex+sun.y*ey+sun.z*ez,n=sun.x*nx+sun.y*ny+sun.z*nz,u=sun.x*ux+sun.y*uy+sun.z*uz;
            heading=Math.Atan2(e,n)*180.0/Math.PI;
            pitch=Math.Asin(Math.Clamp(u,-1.0,1.0))*180.0/Math.PI;
        }

        private static void ApplyExperimentFlags(){
            string path=Path.Combine("Temp","EarthCaptureFlags.txt");
            if(!File.Exists(path)){return;}
            foreach(string line in File.ReadAllLines(path)){
                string flag=line.Trim().ToLowerInvariant();
                if(flag=="valleyhaze=off"){var sky=UnityEngine.Object.FindAnyObjectByType<EarthSkyRenderer>();if(sky!=null){sky.ValleyHaze=false;}report.Append("flag valleyhaze=off\n");}
                else if(flag.StartsWith("aimsun=",StringComparison.Ordinal)){
                    // aimsun=2 は、series の各フレームで、太陽の 2 度下(俯角)へカメラを向ける(太陽の光の揺れを測るため)
                    string[] aim=flag.Substring(7).Split(';');
                    double.TryParse(aim[0],NumberStyles.Float,CultureInfo.InvariantCulture,out aimSunBelowDegrees);aimSun=true;
                    // aimsun=3;0.01 のように後ろに値があれば、フレームごとに俯角をその分だけずらす(円盤が画素をまたぐ動きの再現)
                    if(aim.Length>1){double.TryParse(aim[1],NumberStyles.Float,CultureInfo.InvariantCulture,out aimSunSweepDegrees);}
                    report.Append("flag ").Append(flag).Append('\n');
                }
                else if(flag=="trees=off"||flag=="rocks=off"){
                    foreach(EarthGroundScatter item in UnityEngine.Object.FindObjectsByType<EarthGroundScatter>(FindObjectsInactive.Include)){
                        bool isTree=item.gameObject.name.IndexOf("Tree",StringComparison.OrdinalIgnoreCase)>=0;
                        if((flag=="trees=off")==isTree){item.gameObject.SetActive(false);}
                    }
                    report.Append("flag ").Append(flag).Append('\n');
                }
            }
        }

        private static Light FindSun(){
            foreach(Light light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude)){
                if(light.type==LightType.Directional){return light;}
            }
            return null;
        }

        private static void ParsePoses(string text){
            poses.Clear();
            if(string.IsNullOrEmpty(text)){
                poses.Add(new Pose{Name="global-lon000",Latitude=0,Longitude=0,AltitudeMeters=2.0e7,Pitch=-90});
                poses.Add(new Pose{Name="global-lon090",Latitude=0,Longitude=90,AltitudeMeters=2.0e7,Pitch=-90});
                poses.Add(new Pose{Name="global-lon180",Latitude=0,Longitude=180,AltitudeMeters=2.0e7,Pitch=-90});
                poses.Add(new Pose{Name="global-lon270",Latitude=0,Longitude=-90,AltitudeMeters=2.0e7,Pitch=-90});
                poses.Add(new Pose{Name="global-north",Latitude=89.9,Longitude=0,AltitudeMeters=2.0e7,Pitch=-90});
                return;
            }
            // series:開始,終了,刻み(秒) は、決まった飛行を 1 フレームずつ連続で進めて描き、フレームごとの明るさと前のフレームとの差を series.csv に書く
            // (降下中の光の点滅を数で見るため。姿勢ごとに落ち着くのを待たない)。
            if(text.StartsWith("series:",StringComparison.Ordinal)){
                double[] v=Numbers(text.Substring("series:".Length),3);
                seriesStart=v[0];seriesEnd=v[1];seriesStep=v[2];seriesTime=seriesStart;seriesActive=true;
                poses.Add(new Pose{Name="series"});
                return;
            }
            // flight:0,16,32 は、決まった飛行(EarthFlightPath)のその時刻(秒)の姿勢を撮る。名前は flight-016s など。
            if(text.StartsWith("flight:",StringComparison.Ordinal)){
                foreach(string item in text.Substring("flight:".Length).Split(',')){
                    if(!double.TryParse(item,NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds)){throw new ArgumentException("flight: の時刻を数値として読めません: "+item);}
                    EarthFlightPath.Pose p=EarthFlightPath.Evaluate(seconds);
                    poses.Add(new Pose{Name="flight-"+seconds.ToString("000",CultureInfo.InvariantCulture)+"s",Latitude=p.Latitude,Longitude=p.Longitude,AltitudeMeters=p.AltitudeMeters,Heading=p.Heading,Pitch=p.Pitch});
                }
                if(poses.Count==0){throw new ArgumentException("flight: の時刻が 1 つもありません。");}
                return;
            }
            foreach(string item in text.Split(';')){
                if(string.IsNullOrWhiteSpace(item)){continue;}
                int equal=item.IndexOf('=');
                if(equal<=0){throw new ArgumentException("姿勢は 名前=緯度,経度,高度km,向き,俯角 の形で指定します: "+item);}
                double[] v=Numbers(item.Substring(equal+1),5);
                poses.Add(new Pose{Name=item.Substring(0,equal).Trim(),Latitude=v[0],Longitude=v[1],AltitudeMeters=v[2]*1000.0,Heading=v[3],Pitch=v[4]});
            }
            if(poses.Count==0){throw new ArgumentException("姿勢が 1 つもありません。");}
        }

        private static double[] Numbers(string text,int count){
            string[] parts=text.Split(',');
            if(parts.Length!=count){throw new ArgumentException("数値が "+count+" 個要ります: "+text);}
            var values=new double[count];
            for(int i=0;i<count;i++){
                if(!double.TryParse(parts[i],NumberStyles.Float,CultureInfo.InvariantCulture,out values[i])){throw new ArgumentException("数値として読めません: "+parts[i]);}
            }
            return values;
        }

        private static void Tick(){
            try{
                double now=EditorApplication.timeSinceStartup;
                if(EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
                if(!started){Begin();return;}
                if(setup==null){
                    setup=UnityEngine.Object.FindAnyObjectByType<EarthSurfaceSetup>();
                    orbit=UnityEngine.Object.FindAnyObjectByType<EarthOrbitCamera>();
                    // 決まった飛行が姿勢を上書きしないように止める(撮る姿勢はこの道具が決める)
                    if(orbit!=null&&orbit.TryGetComponent(out EarthFlight flight)){flight.Stop();}
                    if(setup==null||orbit==null||!orbit.TryGetComponent(out camera)){throw new InvalidOperationException("Earth.unity に地表かカメラの部品がありません。EarthSceneBuilder を実行してください。");}
                }
                if(!setup.Initialized){
                    if(setup.Failure!=null){throw new InvalidOperationException("地表を用意できません: "+setup.Failure);}
                    if(now-runStart>StartTimeoutSeconds){throw new TimeoutException("地表の用意が終わりません。");}
                    EditorApplication.QueuePlayerLoopUpdate();
                    return;
                }
                if(target==null){target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32){name="EarthCapture"};}
                if(needNext){needNext=false;Next(now);return;}
                if(seriesActive){SeriesFrame(now);return;}
                Pose pose=poses[index];
                SampleMemory(now,pose.Name);
                EditorApplication.QueuePlayerLoopUpdate();
                Render();
                var renderer=setup.GeometryRenderer;
                int drawn=renderer.DrawnCount;
                if(scatters==null){scatters=setup.GetComponentsInChildren<EarthGroundScatter>();}
                bool scattersDone=true;
                foreach(EarthGroundScatter item in scatters){if(item!=null&&item.PendingCount>0){scattersDone=false;}}
                bool settled=renderer.PendingGeneration==0&&drawn>0&&drawn==lastDrawn&&string.IsNullOrEmpty(renderer.DrawError)&&scattersDone;
                stable=settled?stable+1:0;lastDrawn=drawn;
                bool timeout=now-poseStart>PoseTimeoutSeconds;
                if((stable<StableTicks||now-poseStart<MinimumPoseSeconds)&&!timeout){return;}
                if(timeout){unsettled=true;}
                // 名前が scene- で始まる姿勢は、Scene View も撮る(Game View と Scene View で同じに描けるかを見る)。
                // Scene View は自分の Logical の位置を持つので、Unity の位置を合わせても同じ場所にならない。Omni の自動化の入口で、
                // 設定元を RadialCamera にして位置・向き・画角を合わせ(次の Scene View の描画で反映される)、数フレーム待ってから撮る。
                bool scenePose=pose.Name.StartsWith("scene-",StringComparison.Ordinal);
                if(scenePose&&sceneViewStage==0){sceneViewStage=BeginSceneViewSync();sceneViewTicks=0;if(sceneViewStage==1){return;}}
                if(sceneViewStage==1){
                    sceneViewTicks++;sceneView?.Repaint();
                    if(sceneViewTicks<SceneViewSyncTicks){return;}
                }
                Render();
                Save(pose.Name);
                string sceneViewState=scenePose?SaveSceneView(pose.Name+"-sceneview"):null;
                sceneViewStage=0;
                report.Append(pose.Name).Append(timeout?" UNSETTLED":" settled").Append(sceneViewState!=null?" "+sceneViewState:"")
                    .Append(" latitude=").Append(F(pose.Latitude)).Append(" longitude=").Append(F(pose.Longitude)).Append(" altitudeKm=").Append(F(pose.AltitudeMeters/1000.0))
                    .Append(" heading=").Append(F(pose.Heading)).Append(" pitch=").Append(F(pose.Pitch)).Append(" groundM=").Append(F(orbit.GroundMeters))
                    .Append(" drawn=").Append(drawn).Append(" selected=").Append(renderer.SelectedCount).Append(" deepest=").Append(renderer.DeepestSelectedLevel)
                    .Append(" pending=").Append(renderer.PendingGeneration).Append(" error=").Append(renderer.DrawError??"-")
                    .Append(" sky=").Append(SkyState())
                    .Append(" rocks=").Append(ScatterState())
                    // 岩と木の区画が出た後の Scene BRG の状態(開始時は区画がまだ無く、空で Disabled になる)
                    .Append(" brg=").Append(Omni.BatchRendering.RadialSceneBatchRendererService.BackendState)
                    .Append("/residents=").Append(Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount)
                    .Append("/failure=").Append(string.IsNullOrEmpty(Omni.BatchRendering.RadialSceneBatchRendererService.LastFailureReason)?"-":Omni.BatchRendering.RadialSceneBatchRendererService.LastFailureReason)
                    .Append(" seconds=").Append(F(now-poseStart)).Append('\n');
                Flush();
                Next(now);
            }catch(Exception error){
                Debug.LogException(error);
                report.Append("ERROR ").Append(error.Message).Append('\n');
                Finish(1);
            }
        }

        private static double lastMemorySample=-1;

        // メモリの内訳を 1 秒ごとに memory.csv へ足す(どこが増えるかを分けて見るため)。値は MiB。
        // native = Unity が数えるネイティブの確保、reserved = その予約、mono = C# のヒープ、gfx = グラフィックスドライバーの確保、
        // workingSet / private = プロセス全体、vgGpu = VG の地形データ(GPU)、vgCpu = VG が CPU 側に残す地形データ。
        private static void SampleMemory(double now,string pose){
            if(now-lastMemorySample<1.0||string.IsNullOrEmpty(output)){return;}
            lastMemorySample=now;
            const double MiB=1048576.0;
            string path=Path.Combine(output,"memory.csv");
            if(!File.Exists(path)){File.WriteAllText(path,"seconds,pose,native,reserved,mono,gfx,workingSet,private,vgGpu,vgCpu,drawn,pending\n",new UTF8Encoding(false));}
            var process=System.Diagnostics.Process.GetCurrentProcess();
            var renderer=setup.GeometryRenderer;
            string line=string.Join(",",new[]{
                F(now-runStart),pose,
                F(UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()/MiB),F(UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong()/MiB),
                F(UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong()/MiB),F(UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver()/MiB),
                F(process.WorkingSet64/MiB),F(process.PrivateMemorySize64/MiB),
                F(renderer.AllocatedGeometryBytes/MiB),F(renderer.RetainedCpuGeometryBytes/MiB),
                renderer.DrawnCount.ToString(CultureInfo.InvariantCulture),renderer.PendingGeneration.ToString(CultureInfo.InvariantCulture)});
            File.AppendAllText(path,line+"\n",new UTF8Encoding(false));
        }

        // 地球のシェーダーにコンパイルエラーがあれば記録して true を返す(エラーのまま撮った画像を合格にしない)。
        private static bool ShaderErrors(){
            bool any=false;
            foreach(string path in new[]{EarthSceneBuilder.ShaderPath,EarthSceneBuilder.SkyShaderPath,EarthSceneBuilder.LutShaderPath,EarthSceneBuilder.RockShaderPath}){
                var shader=AssetDatabase.LoadAssetAtPath<Shader>(path);
                if(shader==null){report.Append("SHADER MISSING ").Append(path).Append((char)10);any=true;continue;}
                if(ShaderUtil.ShaderHasError(shader)){
                    any=true;
                    foreach(var message in ShaderUtil.GetShaderMessages(shader)){
                        if(message.severity==UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error){
                            report.Append("SHADER ERROR ").Append(path).Append(": ").Append(message.message).Append(" (").Append(message.file).Append(':').Append(message.line).Append(')').Append((char)10);
                        }
                    }
                }
            }
            return any;
        }

        // 大気の描画の状態(描けていれば ok と、パスを足した回数。描けなければ理由)。
        private static string SkyState(){
            var sky=setup.GetComponent<EarthSkyRenderer>();
            if(sky==null){return "none";}
            return sky.Status==null
                ?"ok/"+sky.EnqueuedCount
                    // 目の位置の光: 太陽(太陽に垂直な面)・空(水平な面)の放射照度の輝度と、太陽の天頂角の余弦。skyRatio = 空 ÷(太陽 × 余弦 + 空)= 水平な日陰と日なたの明るさの比
                    +" light=[sun="+sky.LastSunLuminance.ToString("0.0",CultureInfo.InvariantCulture)+" sky="+sky.LastSkyLuminance.ToString("0.0",CultureInfo.InvariantCulture)
                    +" cosSun="+sky.LastSunCosine.ToString("0.000",CultureInfo.InvariantCulture)
                    +" skyRatio="+(sky.LastSkyLuminance/Mathf.Max(1e-6f,sky.LastSunLuminance*Mathf.Max(0,sky.LastSunCosine)+sky.LastSkyLuminance)).ToString("0.000",CultureInfo.InvariantCulture)+"]"
                    // 自動露出で使った露出(倍。数フレーム遅れ。0 はまだ測れていない)。
                    +" exposure="+sky.LastExposure.ToString("0.00",CultureInfo.InvariantCulture)
                    +" clouds="+sky.ActiveCloudMode+" stages=["+sky.LastStages+"] volume="+(sky.CloudStatus??"-")+" volumeMiB="+(sky.CloudAllocatedBytes/1048576.0).ToString("0.0",CultureInfo.InvariantCulture)+" gpuMs="+sky.GpuMilliseconds
                :"unavailable("+sky.Status+")";
        }

        // 岩の状態(区画の数・岩の数・頂点の数・作る範囲 m・未作成の区画・1 区画を作る時間 ms。置かない理由があればそれ)。
        private static string ScatterState(){
            if(scatters==null||scatters.Length==0){return "none";}
            var text=new StringBuilder();
            foreach(EarthGroundScatter scatter in scatters){
                if(scatter==null){continue;}
                text.Append('[').Append(scatter.Kind).Append(' ');
                if(scatter.Status!=null){text.Append("unavailable(").Append(scatter.Status).Append(")]");continue;}
                text.Append("tiles=").Append(scatter.TileCount).Append(" count=").Append(scatter.RockCount).Append(" forestTrees=").Append(scatter.ForestTreeCount).Append(" vertices=").Append(scatter.VertexCount)
                    .Append(" rangeM=").Append(F(scatter.BuildRange)).Append(" pending=").Append(scatter.PendingCount).Append(" buildMs=").Append(F(scatter.LastBuildMilliseconds));
                // 木の絵(遠くの木): 撮るのにかかった時間(ms)と、GPU の絵の大きさ(MB)
                if(scatter.ImpostorBytes>0){text.Append(" impostorBakeMs=").Append(F(scatter.ImpostorBakeMilliseconds)).Append(" impostorMB=").Append(F(scatter.ImpostorBytes/1048576.0));}
                text.Append(']');
            }
            return text.ToString();
        }

        private static void Next(double now){
            index++;
            SessionState.SetInt(IndexKey,index+1);SessionState.SetBool(UnsettledKey,unsettled);
            if(index>=poses.Count){Finish(ShaderErrors()?1:unsettled?2:0);return;}
            Pose pose=poses[index];
            // boulder で始まる名前: 緯度経度の周り 150 m の大きな岩(半径 1.2 m 以上)を探し、最も近い 1 つを、
            // 向き・俯角で、3 番目の値(km)の距離だけ離れた目の高さ(1.7 m)から見る(岩の見た目を近くで確かめるため)。
            if(pose.Name.StartsWith("boulder",StringComparison.Ordinal)){
                if(TryBoulderPose(pose,out Pose aimed,out string found)){pose=aimed;report.Append(pose.Name).Append(" boulder ").Append(found).Append('\n');}
                else{report.Append(pose.Name).Append(" NO BOULDER\n");}
                poses[index]=pose;
            }
            // 決まった飛行は Play の最初のフレームで始まるので、姿勢を決めるたびに止め直す
            if(orbit.TryGetComponent(out EarthFlight flight)){flight.Stop();}
            orbit.SetPose(pose.Latitude,pose.Longitude,pose.AltitudeMeters,pose.Heading,pose.Pitch);
            stable=0;lastDrawn=-1;poseStart=now;
        }

        private static bool TryBoulderPose(Pose request,out Pose aimed,out string found){
            aimed=request;found=null;
            if(setup==null||setup.Heights==null){return false;}
            // 実行時と同じ seed の岩の配置(EarthGroundScatter と同じ決まり)
            var model=new EarthGroundScatterModel(setup.Heights,EarthDefinition.RadiusMeters);
            const double PerDegree=Math.PI/180.0*EarthDefinition.RadiusMeters;
            double cosLat=Math.Cos(request.Latitude*Math.PI/180.0);
            var keys=new HashSet<long>();
            for(double north=-150;north<=150;north+=20){
                for(double east=-150;east<=150;east+=20){
                    EarthDefinition.Direction(request.Latitude+north/PerDegree,request.Longitude+east/(PerDegree*cosLat),out double x,out double y,out double z);
                    keys.Add(EarthGroundScatterModel.KeyAt(x,y,z));
                }
            }
            double best=double.MaxValue,bestLat=0,bestLon=0;float bestRadius=0;
            foreach(long key in keys){
                foreach(EarthGroundScatterModel.Rock rock in model.Rocks(key)){
                    if(rock.Radius<EarthGroundScatterModel.BoulderRadiusMin){continue;}
                    double r=Math.Sqrt(rock.X*rock.X+rock.Y*rock.Y+rock.Z*rock.Z);
                    EarthRegionMath.LatitudeLongitude(rock.X/r,rock.Y/r,rock.Z/r,out double lat,out double lon);
                    double dn=(lat-request.Latitude)*PerDegree,de=(lon-request.Longitude)*PerDegree*cosLat;
                    double d=dn*dn+de*de;
                    if(d<best){best=d;bestLat=lat;bestLon=lon;bestRadius=rock.Radius;}
                }
            }
            if(best==double.MaxValue){return false;}
            // 岩から、見る向きの反対へ距離だけ下がった所
            double distance=request.AltitudeMeters,heading=request.Heading*Math.PI/180.0;
            aimed.Latitude=bestLat-distance*Math.Cos(heading)/PerDegree;
            aimed.Longitude=bestLon-distance*Math.Sin(heading)/(PerDegree*Math.Cos(bestLat*Math.PI/180.0));
            aimed.AltitudeMeters=1.7;
            found=FormattableString.Invariant($"latitude={bestLat:F6} longitude={bestLon:F6} radius={bestRadius:F2} offsetM={Math.Sqrt(best):F0}");
            return true;
        }

        private static bool seriesActive;
        private static double seriesStart,seriesEnd,seriesStep,seriesTime;
        private static float[] seriesPrevious;
        private static int seriesFrame;
        private static bool seriesPoseSet;

        // 連続の 1 フレーム: 飛行の時刻を進めて姿勢を決め、描いて、明るさ(平均)と前のフレームとの平均の差、雲の段階を書く。
        private static void SeriesFrame(double now){
            Directory.CreateDirectory(output);
            if(seriesFrame==0){File.WriteAllText(Path.Combine(output,"series.csv"),"frame,t,altitudeM,meanLuma,meanAbsDiff,maxBlockDiff,pixelNoise,satPixels,satX,satY,sunLumaSum,stages\n",new UTF8Encoding(false));}
            EarthFlightPath.Pose p=EarthFlightPath.Evaluate(seriesTime);
            if(!seriesPoseSet){
                if(orbit.TryGetComponent(out EarthFlight flight)){flight.Stop();}
                double heading=p.Heading,pitch=p.Pitch;
                if(aimSun){SunAim(p.Latitude,p.Longitude,out heading,out pitch);pitch-=aimSunBelowDegrees+aimSunSweepDegrees*seriesFrame;}
                orbit.SetPose(p.Latitude,p.Longitude,p.AltitudeMeters,heading,pitch);
                seriesPoseSet=true;stable=0;lastDrawn=-1;poseStart=now;
            }
            EditorApplication.QueuePlayerLoopUpdate();
            Render();
            // 地面と岩・木の読み込みが終わるまで、同じ姿勢で描き続ける(実際の降下では読み込みが追いつくので、その状態を撮る)。
            var geometry=setup.GeometryRenderer;
            int drawnNow=geometry.DrawnCount;
            if(scatters==null){scatters=setup.GetComponentsInChildren<EarthGroundScatter>();}
            bool scattersDone=true;
            foreach(EarthGroundScatter item in scatters){if(item!=null&&item.PendingCount>0){scattersDone=false;}}
            bool settledNow=geometry.PendingGeneration==0&&drawnNow>0&&drawnNow==lastDrawn&&scattersDone;
            stable=settledNow?stable+1:0;lastDrawn=drawnNow;
            if(stable<3&&now-poseStart<20){return;}
            seriesPoseSet=false;
            var image=new Texture2D(width,height,TextureFormat.RGB24,false);
            RenderTexture previous=RenderTexture.active;
            Color32[] pixels;
            try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();pixels=image.GetPixels32();}
            finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(image);}
            // 16x16 画素の区画ごとの平均の明るさ(区画ごとの点滅も拾う)
            const int Block=16;
            int bw=width/Block,bh=height/Block;
            var blocks=new float[bw*bh];
            double total=0;
            for(int by=0;by<bh;by++){for(int bx=0;bx<bw;bx++){
                double sum=0;
                for(int y=0;y<Block;y+=2){for(int x=0;x<Block;x+=2){Color32 c=pixels[(by*Block+y)*width+bx*Block+x];sum+=0.2126*c.r+0.7152*c.g+0.0722*c.b;}}
                float mean=(float)(sum/(Block*Block/4)/255.0);blocks[by*bw+bx]=mean;total+=mean;
            }}
            // 画素どうしのざらつき: 左右の隣の平均との差(輝度)の平均。細かい白黒のつぶつぶが多いほど大きい。
            double grain=0;int grainCount=0;
            for(int y=0;y<height;y+=2){for(int x=1;x<width-1;x+=2){
                Color32 a0=pixels[y*width+x-1],b0=pixels[y*width+x],c0=pixels[y*width+x+1];
                double la=0.2126*a0.r+0.7152*a0.g+0.0722*a0.b,lb=0.2126*b0.r+0.7152*b0.g+0.0722*b0.b,lc=0.2126*c0.r+0.7152*c0.g+0.0722*c0.b;
                grain+=Math.Abs(lb-(la+lc)*0.5);grainCount++;
            }}
            grain=grain/Math.Max(1,grainCount)/255.0;
            // 飽和した画素(太陽の円盤とそのにじみ)の数と重心(画面の割合)。太陽の光の強さが揺れていないかを見る。
            int sat=0;double satX=0,satY=0;
            for(int y=0;y<height;y+=2){for(int x=0;x<width;x+=2){
                Color32 c=pixels[y*width+x];
                if(c.r>=200&&c.g>=200&&c.b>=200){sat++;satX+=x;satY+=y;}
            }}
            if(sat>0){satX=satX/sat/width;satY=satY/sat/height;}
            // 太陽の円盤の周り(重心から ±16 画素)の輝度の合計。縁が硬いと、カメラが動くたびに縁の画素が 0 と最大の間で跳ぶ。
            double sunSum=0;
            if(sat>0){
                int cx=(int)(satX*width),cy=(int)(satY*height);
                for(int y=Math.Max(0,cy-16);y<Math.Min(height,cy+17);y++){for(int x=Math.Max(0,cx-16);x<Math.Min(width,cx+17);x++){
                    Color32 c=pixels[y*width+x];sunSum+=0.2126*c.r+0.7152*c.g+0.0722*c.b;
                }}
            }
            double diff=0,maxDiff=0;
            if(seriesPrevious!=null){
                for(int i=0;i<blocks.Length;i++){double d=Math.Abs(blocks[i]-seriesPrevious[i]);diff+=d;if(d>maxDiff){maxDiff=d;}}
                diff/=blocks.Length;
            }
            seriesPrevious=blocks;
            var sky=UnityEngine.Object.FindAnyObjectByType<EarthSkyRenderer>();
            File.AppendAllText(Path.Combine(output,"series.csv"),seriesFrame+","+F(seriesTime)+","+F(p.AltitudeMeters)+","+F(total/blocks.Length)+","+F(diff)+","+F(maxDiff)+","+F(grain)+","+sat+","+F(satX)+","+F(satY)+","+F(sunSum)+","+(sky!=null?(sky.LastStages??"-").Replace(',',';'):"-")+"\n",new UTF8Encoding(false));
            if(seriesFrame%40==0||diff>0.05||(seriesPrevious!=null&&seriesTime>=seriesEnd-seriesStep*0.5)){Save("series-"+seriesFrame.ToString("0000"));}
            seriesFrame++;seriesTime+=seriesStep;
            if(seriesTime>seriesEnd){seriesActive=false;report.Append("series frames=").Append(seriesFrame).Append('\n');Flush();Finish(0);}
        }

        // Scene View の合わせ方の段(0: まだ、1: 合わせを頼んで待っている、2: 合わせられない)と、待ったフレームの数
        private static int sceneViewStage,sceneViewTicks;
        private const int SceneViewSyncTicks=30;
        private static SceneView sceneView;
        private static bool sceneViewOpened;
        private static string sceneViewFailure;

        // Scene View の設定元を RadialCamera にし、位置・向き・画角の合わせを頼む(OmniSceneViewVerification の自動化の入口)。
        // Scene View の窓が無ければ、撮る間だけ開く(撮り終えたら閉じる)。頼めれば 1、できなければ 2(理由は sceneViewFailure)。
        private static int BeginSceneViewSync(){
            sceneViewFailure=null;sceneViewOpened=false;
            sceneView=SceneView.lastActiveSceneView;
            if(sceneView==null&&SceneView.sceneViews.Count>0){sceneView=SceneView.sceneViews[0] as SceneView;}
            if(sceneView==null){sceneView=EditorWindow.CreateWindow<SceneView>();sceneViewOpened=sceneView!=null;}
            if(sceneView==null){sceneViewFailure="no-sceneview";return 2;}
            sceneView.Focus();
            try{
                Omni.Editor.Diagnostics.OmniSceneViewVerification.ConfigureRadialModeForVerification(true);
                Omni.Editor.Diagnostics.OmniSceneViewVerification.RequestViewSyncToRadialSourceForVerification();
            }catch(Exception error){sceneViewFailure=error.Message.Replace(' ','_');return 2;}
            return 1;
        }

        // 合わせた後の Scene View のカメラで描き、画像にする(カメラは動かさない)。
        private static string SaveSceneView(string name){
            try{
                if(sceneViewStage!=1||sceneView==null||sceneView.camera==null){return "sceneview=failed("+(sceneViewFailure??"none")+")";}
                Camera sceneCamera=sceneView.camera;
                RenderTexture previous=sceneCamera.targetTexture;
                try{sceneCamera.targetTexture=target;sceneCamera.Render();}
                finally{sceneCamera.targetTexture=previous;}
                Save(name);
                return "sceneview=saved";
            }finally{
                if(sceneViewOpened&&sceneView!=null){sceneView.Close();}
                sceneView=null;sceneViewOpened=false;
            }
        }

        private static void Render(){
            RenderTexture previous=camera.targetTexture;
            try{camera.targetTexture=target;camera.Render();}
            finally{camera.targetTexture=previous;}
        }

        private static void Save(string name){
            var image=new Texture2D(width,height,TextureFormat.RGB24,false);
            RenderTexture previous=RenderTexture.active;
            try{
                RenderTexture.active=target;image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();
                File.WriteAllBytes(Path.Combine(output,name+".png"),image.EncodeToPNG());
            }finally{
                RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(image);
            }
        }

        // 記録をファイルの末尾へ足す(読み直しで消えないように、その都度書く)。
        private static void Flush(){
            if(report.Length==0||string.IsNullOrEmpty(output)){return;}
            Directory.CreateDirectory(output);
            File.AppendAllText(Path.Combine(output,"report.txt"),report.ToString(),new UTF8Encoding(false));
            report.Clear();
        }

        private static void Finish(int code){
            EditorApplication.update-=Tick;
            SessionState.SetBool(ActiveKey,false);
            try{
                report.Append("exit=").Append(code).Append('\n');
                Flush();
                if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);target=null;}
            }finally{
                End(code);
            }
        }

        private static string F(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);

        private static bool HasArgument(string name)=>Array.IndexOf(Environment.GetCommandLineArgs(),name)>=0;

        private static string Argument(string name){
            string[] arguments=Environment.GetCommandLineArgs();
            int at=Array.IndexOf(arguments,name);
            return at>=0&&at+1<arguments.Length?arguments[at+1]:null;
        }
    }
}
