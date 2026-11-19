using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Streaming;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using VirtualGeometry.World;

namespace Omni.Moon.Editor{
    /// <summary>
    /// Moon.unity を Play して、周回の主な段階ごとに、ストリーミングが落ち着くまで待ち、Cell・色のタイル・通信量を記録し、画像を撮る(batchmode の確認用)。
    /// 結果は TestResults/Streaming/moon-play/ の report.txt と step-*.png。ディスクキャッシュは既定で空にして始める(2 回目の実行の比較には -moonKeepCache)。
    /// 入口: -executeMethod Omni.Moon.Editor.MoonPlayCheck.RunCommandLine。終了コード 0 = 全段階を撮った、2 = 時間切れ。
    /// </summary>
    public static class MoonPlayCheck{
        private const string ActiveKey="MoonPlayCheck.Active";
        private const string PlayRequestedKey="MoonPlayCheck.PlayRequested";
        // 開いている Editor から始めたときの起動の指定(空白で区切る)。空ならコマンドラインを読む(batch)。
        private const string ArgumentsKey="MoonPlayCheck.Arguments";
        private const string OutputFolder="TestResults/Streaming/moon-play";
        private static int Width=>ParseSize(0,1280);
        private static int Height=>ParseSize(1,720);
        // -moonSize 3840x2160: 計測を GPU 律速に寄せるための解像度(撮影の既定は 1280x720)。
        private static int ParseSize(int axis,int fallback){
            string size=ArgumentValue("-moonSize");
            if(string.IsNullOrEmpty(size)){return fallback;}
            string[] parts=size.Split('x');
            return parts.Length==2&&int.TryParse(parts[axis],out int value)?value:fallback;
        }
        // -moonStepTimeout 120: 1 段階の待ちの上限(秒)。RadialCamera が有効だと、地面の近くで約 1200 Cell を作るので 40 秒を超える。
        private static double StepTimeoutSeconds=>double.TryParse(ArgumentValue("-moonStepTimeout"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double seconds)?seconds:40;
        // 全体の制限時間(秒)。長い動画の撮影は -moonTotalTimeout で延ばす。
        private static double TotalTimeoutSeconds=>double.TryParse(ArgumentValue("-moonTotalTimeout"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double seconds)?seconds:1800;
        // 周回の経路の時刻(秒)。Player の記録(MoonPlayerCapture)と同じ。
        private static readonly double[] NormalProbeTimes=MoonCheckPoses.TourSeconds;
        // 診断の表示(-moonDebugViews): 全球と Tycho の近くを、通常・照明なし・法線・slice・N·L・視線で撮る。
        private static readonly double[] DebugProbeTimes={0,0,0,80,80,80};
        private static readonly int[] DebugProbeModes={1,6,7,1,6,7};
        // 地面の確認(-moonGround): 経路に依らず姿勢を固定して撮る(POM の有無・Radial の有無の比較用)。Player の記録と同じ姿勢。
        private static readonly MoonWaypoint[] GroundPoses=MoonCheckPoses.Ground;
        private static MoonWaypoint[] manualPoses;
        private static string outputFolder=>ArgumentValue("-moonOut")??OutputFolder;
        private static double[] ProbeTimes=NormalProbeTimes;
        private static int[] ProbeModes;
        private static readonly int DebugViewId=Shader.PropertyToID("_MoonDebugView");

        private enum Phase{Seek,Settle}

        private static bool started;
        private static MoonStreamingSetup setup;
        private static MoonOrbitTour tour;
        private static Camera camera;
        private static RenderTexture target;
        private static int step;
        private static Phase phase;
        private static int stableFrames;
        private static int lastFrame=-1;
        private static double stepStart,totalStart;
        private static int stepFirstFrame;
        private static string lastLevels;
        private static readonly StringBuilder report=new StringBuilder();

        public static void RunCommandLine(){
            try{
                if(!HasArgument("-moonKeepCache")){
                    string cache=Path.Combine(Application.persistentDataPath,"OmniStreaming","Moon");
                    if(Directory.Exists(cache)){Directory.Delete(cache,true);}
                }
                Directory.CreateDirectory(outputFolder);
                foreach(string old in Directory.GetFiles(outputFolder)){File.Delete(old);}
                SessionState.SetBool(ActiveKey,true);
                SessionState.SetBool(PlayRequestedKey,false);
                // Play に入るのは Tick が行う: ドメインを再読み込みすると、開いていたシーンが空に戻ることがあるため、再読み込みの後でシーンを開き直して Play に入る。
                Resume();
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// 開いている Editor で撮る(共有の Editor を閉じない)。起動の指定は batch と同じ書き方を空白で区切って渡す(例: "-moonGround -moonOut TestResults/Moon/x")。
        /// 終わったら Play を止め、report.txt を書く(Editor は終了しない)。読み込みのキャッシュは消さない。
        /// </summary>
        public static string RunInEditor(string arguments){
            if(SessionState.GetBool(ActiveKey,false)){throw new InvalidOperationException("MoonPlayCheck is already running.");}
            if(EditorApplication.isPlaying){throw new InvalidOperationException("MoonPlayCheck needs Edit Mode to start.");}
            SessionState.SetString(ArgumentsKey,arguments??string.Empty);
            started=false;step=0;report.Clear();manualPoses=null;ProbeTimes=NormalProbeTimes;ProbeModes=null;waitingSince=-1;lastFrame=-1;
            Directory.CreateDirectory(outputFolder);
            foreach(string old in Directory.GetFiles(outputFolder)){File.Delete(old);}
            SessionState.SetBool(ActiveKey,true);
            SessionState.SetBool(PlayRequestedKey,false);
            Resume();
            return "started; output="+outputFolder;
        }

        private static string[] Arguments(){
            string stored=SessionState.GetString(ArgumentsKey,string.Empty);
            return string.IsNullOrEmpty(stored)?Environment.GetCommandLineArgs():stored.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
        }

        private static string ArgumentValue(string name){
            string[] arguments=Arguments();
            for(int i=0;i+1<arguments.Length;i++){if(arguments[i]==name){return arguments[i+1];}}
            return null;
        }

        private static bool HasArgument(string name){
            foreach(string argument in Arguments()){if(argument==name){return true;}}
            return false;
        }

        [InitializeOnLoadMethod]
        private static void Resume(){
            if(!SessionState.GetBool(ActiveKey,false)){return;}
            EditorApplication.update-=Tick;
            EditorApplication.update+=Tick;
        }

        private static double nextHeartbeat;

        // 進捗の確認用(batch ではログだけが手がかり)。数秒ごとに、どこまで進んだかを1行出す。
        private static void Heartbeat(string where){
            double now=EditorApplication.timeSinceStartup;
            if(now<nextHeartbeat){return;}
            nextHeartbeat=now+3.0;
            Debug.Log("[MoonPlayCheck] "+where+"  frame="+Time.frameCount+"  step="+step+"  phase="+phase+"  stable="+stableFrames);
        }

        private static double waitingSince=-1;

        private static void Tick(){
            if(!EditorApplication.isPlaying){
                if(EditorApplication.isCompiling||EditorApplication.isUpdating){Heartbeat("compiling/updating");return;}
                if(!SessionState.GetBool(PlayRequestedKey,false)){
                    EditorSceneManager.OpenScene(MoonSceneBuilder.ScenePath,OpenSceneMode.Single);
                    SessionState.SetBool(PlayRequestedKey,true);
                    Debug.Log("[MoonPlayCheck] scene opened ("+UnityEngine.SceneManagement.SceneManager.GetActiveScene().path+"); entering Play");
                    EditorApplication.isPlaying=true;
                }
                Heartbeat("not playing yet");
                return;
            }
            if(!started){
                if(waitingSince<0){waitingSince=EditorApplication.timeSinceStartup;}
                var active=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                var foundSetup=UnityEngine.Object.FindAnyObjectByType<MoonStreamingSetup>();
                var foundTour=UnityEngine.Object.FindAnyObjectByType<MoonOrbitTour>();
                Heartbeat("waiting for the scene objects  scene='"+active.path+"' roots="+active.rootCount+" setup="+(foundSetup!=null)+" initialized="+(foundSetup!=null&&foundSetup.Initialized)+
                    " enabled="+(foundSetup!=null&&foundSetup.isActiveAndEnabled)+" tour="+(foundTour!=null));
                // Enter Play Mode Options で Scene を再読み込みしない設定だと、Awake が呼ばれないことがある。初期化は冪等なので、ここで呼ぶ。
                if(foundSetup!=null&&!foundSetup.Initialized&&EditorApplication.timeSinceStartup-waitingSince>2.0){
                    Debug.Log("[MoonPlayCheck] MoonStreamingSetup was not initialized by Awake; calling Initialize()");
                    foundSetup.Initialize();
                }
                if(!Initialize()){
                    if(EditorApplication.timeSinceStartup-waitingSince>120){Finish(3,"the scene objects never became ready");}
                    return;
                }
            }
            Heartbeat("running");
            if(Time.frameCount==lastFrame){return;}
            lastFrame=Time.frameCount;
            double now=EditorApplication.timeSinceStartup;
            if(now-totalStart>TotalTimeoutSeconds){Finish(2,"total timeout");return;}
            try{
                if(phase==Phase.Seek){
                    if(manualPoses!=null){tour.ManualPose=manualPoses[step];}else{tour.Seek(ProbeTimes[step]);}
                    Shader.SetGlobalFloat(DebugViewId,ProbeModes!=null?ProbeModes[step]:0);
                    phase=Phase.Settle;stableFrames=0;stepStart=now;stepFirstFrame=Time.frameCount;
                    popPrevious=null;popFrames=0;popChangedFrames=0;popSum=0;popPixels=0;
                    return;
                }
                if(HasArgument("-moonPop")){SamplePop();}
                StreamingStats stats=setup.Streaming.Host.GetStats();
                PlanetHeightTerrainSource terrain=setup.Terrain;
                // Cell の生成待ちが無く、選んだ Cell の階層の構成が前の frame から変わらないことも条件にする(子の生成中は親を描き続けるので、未準備の数には出ない)。
                string levels=terrain.DescribeSelectedLevels();
                bool refined=terrain.PendingGeneration==0&&levels==lastLevels;
                lastLevels=levels;
                bool calm=stats.Pending==0&&stats.InFlightRequests==0&&terrain.LastNotReadyCells==0&&!tour.WaitingForTerrain&&refined;
                stableFrames=calm?stableFrames+1:0;
                bool timedOut=now-stepStart>StepTimeoutSeconds;
                if(stableFrames>=20||timedOut){
                    Capture(now-stepStart,timedOut);
                    if(HasArgument("-moonTiming")){MeasureRender();}
                    step++;phase=Phase.Seek;
                    if(step>=ProbeTimes.Length){Finish(0,"done");}
                }
            }catch(Exception error){
                report.AppendLine("EXCEPTION: "+error);
                Finish(1,"exception");
            }
        }

        // 分割の見え方(-moonPop): 姿勢を固定したまま Cell が細かくなっていく間、前の frame との画素の差を数える(カメラは動かないので、差は Cell の切り替わりだけ)。
        // 姿勢へ移った最初の frame は比べない(視点の跳びの差になるため)。
        private static Color32[] popPrevious;
        private static int popFrames,popChangedFrames;
        private static double popSum;
        private static long popPixels;

        private static void SamplePop(){
            if(Time.frameCount<=stepFirstFrame+1){popPrevious=null;return;}
            RenderTexture previous=RenderTexture.active;
            RenderTexture.active=target;
            var texture=new Texture2D(Width,Height,TextureFormat.RGBA32,false);
            texture.ReadPixels(new Rect(0,0,Width,Height),0,0);
            RenderTexture.active=previous;
            Color32[] pixels=texture.GetPixels32();
            UnityEngine.Object.DestroyImmediate(texture);
            if(popPrevious!=null&&popPrevious.Length==pixels.Length){
                double sum=0;int changed=0;
                for(int i=0;i<pixels.Length;i++){
                    int d=Math.Abs(pixels[i].r-popPrevious[i].r)+Math.Abs(pixels[i].g-popPrevious[i].g)+Math.Abs(pixels[i].b-popPrevious[i].b);
                    sum+=d;if(d>=24){changed++;}
                }
                popFrames++;popSum+=sum/(3.0*pixels.Length);popPixels+=changed;
                if(changed>0){
                    popChangedFrames++;
                    // -moonPopSave: 変わった frame とその前の frame を保存する(切り替わりの前後を、周波数ごとに分けて外で測るため)。
                    if(HasArgument("-moonPopSave")){
                        string prefix=Path.Combine(outputFolder,"pop-"+step.ToString("00")+"-");
                        int frame=Time.frameCount-stepFirstFrame;
                        if(popSavedFrame!=frame-1){SavePopFrame(prefix+(frame-1).ToString("0000")+".png",popPrevious);}
                        SavePopFrame(prefix+frame.ToString("0000")+".png",pixels);
                        popSavedFrame=frame;
                    }
                }
            }
            popPrevious=pixels;
        }

        private static int popSavedFrame=-10;

        private static void SavePopFrame(string file,Color32[] pixels){
            var texture=new Texture2D(Width,Height,TextureFormat.RGBA32,false);
            texture.SetPixels32(pixels);
            File.WriteAllBytes(file,ImageConversion.EncodeToPNG(texture));
            UnityEngine.Object.DestroyImmediate(texture);
        }

        // 計測(-moonTiming): 撮影した姿勢のまま、カメラを 8 回描いて温めてから、60 回描いて最後に画素を 1 つ読み戻し(GPU の完了を待つ)、1 回あたりの時間を求める。
        // CPU(カリング・VG の選択)も含むので、POM の有無・影の有無で比べる(同じ姿勢の差が POM の分)。
        private static void MeasureRender(){
            for(int i=0;i<8;i++){camera.Render();}
            var one=new Texture2D(1,1,TextureFormat.RGBA32,false);
            RenderTexture previous=RenderTexture.active;
            RenderTexture.active=target;one.ReadPixels(new Rect(0,0,1,1),0,0);
            const int frames=30,repeats=5;
            double best=double.MaxValue,total=0;
            for(int r=0;r<repeats;r++){
                double start=EditorApplication.timeSinceStartup;
                for(int i=0;i<frames;i++){camera.Render();}
                one.ReadPixels(new Rect(0,0,1,1),0,0);
                double seconds=EditorApplication.timeSinceStartup-start;
                best=Math.Min(best,seconds);total+=seconds;
            }
            RenderTexture.active=previous;
            UnityEngine.Object.DestroyImmediate(one);
            report.AppendLine("  timing: min "+(1000.0*best/frames).ToString("0.00")+" ms, mean "+(1000.0*total/(frames*repeats)).ToString("0.00")+" ms per camera.Render (30 frames x 5, synchronized by a readback) at "+Width+"x"+Height);
        }

        private static bool Initialize(){
            if(HasArgument("-moonDebugViews")){ProbeTimes=DebugProbeTimes;ProbeModes=DebugProbeModes;Shader.SetGlobalTexture("_MoonDebugEquirect",UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(MoonAlbedoPackBuilder.LrocPath));}
            // -moonTimes 0,200: 周回の撮る時刻(秒、カンマ区切り)。既定は MoonCheckPoses.TourSeconds の全部。
            string times=ArgumentValue("-moonTimes");
            if(!string.IsNullOrEmpty(times)){
                var parsed=new List<double>();
                foreach(string text in times.Split(',')){
                    // a:b:fps は、周回の a 秒から b 秒までを 1/fps 秒刻みに(動画用)。
                    string[] range=text.Split(':');
                    if(range.Length==3&&double.TryParse(range[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double from)&&double.TryParse(range[1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double to)&&double.TryParse(range[2],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double fps)&&fps>0){
                        for(double t=from;t<=to+1e-9;t+=1.0/fps){parsed.Add(t);}
                    }else if(double.TryParse(text,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double value)){parsed.Add(value);}
                }
                if(parsed.Count>0){ProbeTimes=parsed.ToArray();}
            }
            setup=UnityEngine.Object.FindAnyObjectByType<MoonStreamingSetup>();
            tour=UnityEngine.Object.FindAnyObjectByType<MoonOrbitTour>();
            camera=tour!=null?tour.GetComponent<Camera>():null;
            if(setup==null||tour==null||camera==null||!setup.Initialized){return false;}
            if(HasArgument("-moonGround")){
                manualPoses=GroundPoses;
                ProbeTimes=new double[GroundPoses.Length];
                string only=ArgumentValue("-moonPose");
                if(!string.IsNullOrEmpty(only)){
                    var chosen=new List<MoonWaypoint>();
                    foreach(string name in only.Split(',')){foreach(MoonWaypoint pose in GroundPoses){if(pose.Name==name){chosen.Add(pose);}}}
                    manualPoses=chosen.ToArray();ProbeTimes=new double[manualPoses.Length];
                }
            }
            string debugView=ArgumentValue("-moonView");
            if(!string.IsNullOrEmpty(debugView)&&int.TryParse(debugView,out int viewMode)){
                ProbeModes=new int[ProbeTimes.Length];
                for(int i=0;i<ProbeModes.Length;i++){ProbeModes[i]=viewMode;}
            }
            // 穴の検出: 背景を洋紅にして、地面の中に洋紅が残っていないか(Depth Priming の穴)を画像で数える。
            // 太陽(URP の主光源)の強さと色を撮る前に変える(明暗をアポロ写真の目標に合わせる調整用): -moonSunIntensity F、-moonSunColor white。
            Light sunLight=RenderSettings.sun;
            string sunIntensity=ArgumentValue("-moonSunIntensity");
            if(sunLight!=null&&!string.IsNullOrEmpty(sunIntensity)&&float.TryParse(sunIntensity,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float sunIntensityValue)){sunLight.intensity=sunIntensityValue;}
            if(sunLight!=null&&ArgumentValue("-moonSunColor")=="white"){sunLight.color=Color.white;}
            if(sunLight!=null){report.AppendLine("sun: intensity="+sunLight.intensity.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" color="+sunLight.color);}
            if(ArgumentValue("-moonBackground")=="magenta"){camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(1,0,1,1);}
            // メッシュより細かい凹凸: off = 足さない、nocomp = メッシュが落とした octave だけ(頂点の法線が弱めた分は補わない)。
            string detail=ArgumentValue("-moonDetail");
            if(detail=="off"){setup.DetailEnabled=false;}else if(detail=="nocomp"){setup.DetailCompensate=false;}
            string minimumWeight=ArgumentValue("-moonDetailMinWeight");
            if(!string.IsNullOrEmpty(minimumWeight)&&float.TryParse(minimumWeight,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float weightValue)){setup.DetailMinimumWeight=weightValue;}
            if(ArgumentValue("-moonRadial")=="off"){
                var radial=camera.GetComponent<Omni.RadialCamera>();
                if(radial!=null){radial.enabled=false;}
            }
            setup.Terrain.CollectCameraDiagnostics=true;
            // -moonPixels N: Cell の目標の画素数(大きいほど粗いメッシュ)。粗いメッシュで、shader の細部がメッシュの細部の代わりになるかを比べる。
            // -moonBudget F: 1 回の選択で選ぶ Cell の数の上限を、pool の F 倍にする(既定 0.2)。Cell が細かい構成で、上限に達して近くの Cell が欠けるのを避ける(実験用)。
            // -moonOcclusion off / -moonFrustum off: GPU のオクルージョンカリング / 視錐台カリングを切る(Cell が欠ける原因の切り分け)。
            if(ArgumentValue("-moonOcclusion")=="off"){setup.Terrain.EnableOcclusionCulling=false;}
            if(ArgumentValue("-moonFrustum")=="off"){setup.Terrain.EnableFrustumCulling=false;}
            string budget=ArgumentValue("-moonBudget");
            if(!string.IsNullOrEmpty(budget)&&float.TryParse(budget,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float budgetValue)){setup.Terrain.SelectedBudgetFraction=budgetValue;}
            string pixels=ArgumentValue("-moonPixels");
            if(!string.IsNullOrEmpty(pixels)&&float.TryParse(pixels,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float pixelValue)){setup.Terrain.TargetPixels=pixelValue;}
            // -moonAA none|fxaa|smaa|msaa2|msaa4: アンチエイリアスの方式(月の縁のジャギーの確認用。既定は MoonOrbitTour が実行時に SMAA にする)。fxaa/smaa はカメラの後処理、msaa は URP 資産のサンプル数。
            string antialiasing=ArgumentValue("-moonAA");
            if(!string.IsNullOrEmpty(antialiasing)){
                var cameraData=camera.GetUniversalAdditionalCameraData();
                if(antialiasing=="none"){
                    cameraData.antialiasing=UnityEngine.Rendering.Universal.AntialiasingMode.None;
                }else if(antialiasing=="fxaa"||antialiasing=="smaa"){
                    cameraData.renderPostProcessing=true;
                    cameraData.antialiasing=antialiasing=="fxaa"?UnityEngine.Rendering.Universal.AntialiasingMode.FastApproximateAntialiasing:UnityEngine.Rendering.Universal.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                    cameraData.antialiasingQuality=UnityEngine.Rendering.Universal.AntialiasingQuality.High;
                }else if(antialiasing.StartsWith("msaa")&&int.TryParse(antialiasing.Substring(4),out int samples)&&UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp){
                    urp.msaaSampleCount=samples;
                }
                report.AppendLine("antialiasing: "+antialiasing);
            }
            target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32){name="MoonPlayCheck"};
            camera.targetTexture=target;
            tour.Paused=true;
            started=true;step=0;phase=Phase.Seek;totalStart=EditorApplication.timeSinceStartup;
            report.AppendLine("Moon play check  "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("source: "+setup.Streaming.Location+"  http="+setup.Streaming.IsHttp+"  simulated="+(setup.Streaming.Impaired!=null));
            report.AppendLine("graphics: "+SystemInfo.graphicsDeviceType+"  "+SystemInfo.graphicsDeviceName+"   tiles: "+(setup.TileCache!=null?(setup.TileCache.IsBc1?"BC1":"RGBA32"):"none"));
            report.AppendLine("terrain: "+(setup.Displacement?"displacement (coarse layer in the mesh)":"no displacement")+"  targetPixels="+setup.Terrain.TargetPixels+"  maximumLevel="+setup.Terrain.MaximumLevel);
            report.AppendLine("detail: enabled="+setup.DetailEnabled+" compensate="+setup.DetailCompensate+" minimumWeight="+setup.DetailMinimumWeight+"  displacementRange="+setup.DisplacementRange.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
            return true;
        }

        private static void Capture(double seconds,bool timedOut){
            MoonWaypoint waypoint=manualPoses!=null?manualPoses[step]:MoonTourMath.Evaluate(tour.Route,ProbeTimes[step],out _);
            RenderTexture previous=RenderTexture.active;
            RenderTexture.active=target;
            var texture=new Texture2D(Width,Height,TextureFormat.RGBA32,false);
            texture.ReadPixels(new Rect(0,0,Width,Height),0,0);
            texture.Apply();
            RenderTexture.active=previous;
            Color32[] pixels=texture.GetPixels32();
            int lit=0;double luminance=0;
            for(int i=0;i<pixels.Length;i++){
                int max=Math.Max(pixels[i].r,Math.Max(pixels[i].g,pixels[i].b));
                if(max>12){lit++;luminance+=0.2126*pixels[i].r+0.7152*pixels[i].g+0.0722*pixels[i].b;}
            }
            string file=Path.Combine(outputFolder,"step-"+step.ToString("00")+"-"+waypoint.Name.Replace(' ','_')+(ProbeModes!=null?"-view"+ProbeModes[step]:"")+".png");
            File.WriteAllBytes(file,ImageConversion.EncodeToPNG(texture));
            UnityEngine.Object.DestroyImmediate(texture);

            StreamingStats stats=setup.Streaming.Host.GetStats();
            PlanetHeightTerrainSource terrain=setup.Terrain;
            StreamedCellTileSourceView tiles=StreamedCellTileSourceView.Of(setup);
            int frames=Time.frameCount-stepFirstFrame;
            report.AppendLine();
            report.AppendLine("[step "+step+"] "+waypoint.Name+"  t="+ProbeTimes[step]+"s  altitude="+tour.AltitudeMeters.ToString("0.###")+" m  lat="+tour.LatitudeDegrees.ToString("0.00")+" lon="+tour.LongitudeDegrees.ToString("0.00"));
            report.AppendLine("  settle: "+seconds.ToString("0.00")+" s over "+frames+" frames"+(timedOut?"  ** TIMED OUT **":"")+"  waitingForTerrain="+tour.WaitingForTerrain+"  pendingGeneration="+terrain.PendingGeneration);
            report.AppendLine("  cells: used="+terrain.UsedSlots+" drawn="+terrain.LastDrawnCells+" notReady="+terrain.LastNotReadyCells+" built="+terrain.BuiltCells+" fromHeightSource="+terrain.CellsFromHeightSource+
                " failed="+terrain.FailedCells+" unavailable="+terrain.UnavailableCells+" starved="+terrain.StarvedRequests+" evictions="+terrain.Evictions);
            // 分割の深さ: 最深の階層と、その quad が真下で画面の何画素か(目標 TargetPixels に届いて止まったのか、上限・pool で止まったのかの切り分け)。
            int deepest=-1;
            foreach(string part in terrain.DescribeSelectedLevels().Split(',')){
                int colon=part.IndexOf(':');
                if(colon>0&&int.TryParse(part.Substring(0,colon),out int level)){deepest=Math.Max(deepest,level);}
            }
            if(deepest>=0){
                double quad=MoonDefinition.QuadArcMeters(deepest),altitude=Math.Max(tour.AltitudeMeters,1e-3);
                report.AppendLine("  levels: "+terrain.DescribeSelectedLevels()+"  deepest=L"+deepest+" quad="+quad.ToString("0.#####")+" m  ~"+(quad*terrain.LastProjectionScale/altitude).ToString("0.0")+
                    " px straight down (target "+MoonDefinition.TargetPixels+", max L"+MoonDefinition.MaximumLevel+")  projection="+terrain.LastProjectionScale.ToString("0.0"));
            }
            if(terrain.CameraDiagnostics.TryGetValue(camera.name,out string selection)){report.AppendLine("  selection: "+selection);}
            if(HasArgument("-moonPop")){
                report.AppendLine("  pop: frames="+popFrames+" changedFrames="+popChangedFrames+" meanAbsDiffSum="+popSum.ToString("0.000")+" changedPixelsSum="+popPixels);
            }
            report.AppendLine("  heights: resident="+stats.Resident+" pending="+stats.Pending+" failed="+stats.Failed+" absent="+stats.Absent+" unavailable="+stats.Unavailable+
                "  requests="+stats.RequestsCompleted+" (failed "+stats.RequestsFailed+", merged "+stats.Coalesced+")  downloaded="+(stats.BytesReceived/1048576.0).ToString("0.00")+" MB  storeHits="+stats.StoreHits+
                "  integrityFailures="+stats.IntegrityFailures+" decodeFailures="+stats.DecodeFailures);
            report.AppendLine("  colors: "+tiles);
            if(setup.Tiles!=null&&HasArgument("-moonDebugViews")){
                foreach(var pair in setup.Tiles.LastWrites){
                    if(pair.Key.Level<=2){report.AppendLine("  cell "+pair.Key.Face+"/"+pair.Key.Level+"/"+pair.Key.X.Low+"/"+pair.Key.Y.Low+" -> "+pair.Value);}
                }
                // slice の中身(CPU の写し)を BC1 から展開し、元の画像を同じ方向で引いた平均と比べる。
                var lroc=MoonAlbedoPackBuilder.LoadLroc();
                VirtualGeometry.Streaming.CellTileCache cache=setup.TileCache;
                foreach(var pair in setup.Tiles.LastWrites){
                    PlanetCellKey cell=pair.Key;
                    if(cell.Level!=1){continue;}
                    var streamKey=new StreamKey(MoonDefinition.AlbedoLayer,cell.Face,cell.Level,(uint)cell.X.Low,(uint)cell.Y.Low);
                    if(!cache.TryGetSlice(in streamKey,0,out int slice)){report.AppendLine("  slicecheck "+streamKey+": no slice");continue;}
                    var raw=cache.Texture.GetPixelData<byte>(0,slice);
                    byte[] rgba=Omni.Streaming.Formats.Bc1.DecodeImage(raw.ToArray(),cache.TileSize,cache.TileSize);
                    int full=cache.TileSize,border=MoonDefinition.AlbedoBorder,size=full-2*border;
                    double tr=0,er=0;int n=0;
                    for(int j=0;j<size;j+=4){for(int i=0;i<size;i+=4){
                        int index=((j+border)*full+(i+border))*4;
                        VirtualGeometry.Streaming.CubeGridMap.DirectionFromCell(cell.Face,cell.Level,(uint)cell.X.Low,(uint)cell.Y.Low,(i+0.5)/size,(j+0.5)/size,out double x,out double y,out double z);
                        lroc.Sample(x,y,z,out byte r,out byte g,out byte b);
                        tr+=rgba[index];er+=r;n++;
                    }}
                    // GPU 側の中身: slice を shader で RenderTexture へ写して読み、同じ平均を求める。
                    string gpu="";
                    try{
                        var probe=new Material(Shader.Find("Hidden/Omni/MoonSliceProbe"));
                        var target=RenderTexture.GetTemporary(full,full,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
                        probe.SetTexture("_MoonTiles",cache.Texture);probe.SetFloat("_Slice",slice);
                        Graphics.Blit(null,target,probe);
                        var previousTarget=RenderTexture.active;RenderTexture.active=target;
                        var readback=new Texture2D(full,full,TextureFormat.RGBA32,false,true);
                        readback.ReadPixels(new Rect(0,0,full,full),0,0);RenderTexture.active=previousTarget;
                        var data=readback.GetPixels32();
                        double gr=0;int gn=0;
                        for(int j=0;j<size;j+=4){for(int i=0;i<size;i+=4){gr+=data[(j+border)*full+(i+border)].r;gn++;}}
                        gpu=" gpuMeanR(raw linear?)="+(gr/gn).ToString("0.0");
                        UnityEngine.Object.DestroyImmediate(readback);UnityEngine.Object.DestroyImmediate(probe);RenderTexture.ReleaseTemporary(target);
                    }catch(Exception error){gpu=" gpu=EXC "+error.Message;}
                    report.AppendLine("  slicecheck "+cell.Face+"/"+cell.Level+"/"+cell.X.Low+"/"+cell.Y.Low+" slice "+slice+": sliceMeanR="+(tr/n).ToString("0.0")+" expectedMeanR="+(er/n).ToString("0.0")+gpu);
                }
            }
            foreach(string line in setup.Streaming.Host.DescribePending(6)){report.AppendLine("  pending: "+line);}
            report.AppendLine("  image: lit="+(100.0*lit/pixels.Length).ToString("0.0")+"%  meanLuminance(lit)="+(lit>0?luminance/lit:0).ToString("0.0")+"  -> "+file);
        }

        private readonly struct StreamedCellTileSourceView{
            private readonly string text;
            private StreamedCellTileSourceView(string text){this.text=text;}
            public override string ToString()=>this.text;
            public static StreamedCellTileSourceView Of(MoonStreamingSetup setup){
                var tiles=setup.Tiles;
                if(tiles==null){return new StreamedCellTileSourceView("(no tile source)");}
                return new StreamedCellTileSourceView("onGpu="+tiles.Cache.Count+"/"+tiles.Cache.Capacity+" uploads="+tiles.Cache.Uploads+" evictions="+tiles.Cache.Evictions+" rejected="+tiles.Cache.Rejected+
                    "  drawn exact/ancestor/none="+tiles.ExactTiles+"/"+tiles.AncestorTiles+"/"+tiles.MissingTiles);
            }
        }

        private static void Finish(int code,string reason){
            try{
                report.AppendLine();
                report.AppendLine("result: "+reason+" (exit "+code+")");
                if(setup!=null&&setup.Initialized){
                    StreamingStats stats=setup.Streaming.Host.GetStats();
                    report.AppendLine("total: requests="+stats.RequestsCompleted+" downloaded="+(stats.BytesReceived/1048576.0).ToString("0.00")+" MB storeHits="+stats.StoreHits+" frames="+Time.frameCount);
                }
                File.WriteAllText(Path.Combine(outputFolder,"report.txt"),report.ToString());
                Debug.Log(report.ToString());
            }catch(Exception error){Debug.LogException(error);}
            SessionState.SetBool(ActiveKey,false);
            if(camera!=null){camera.targetTexture=null;}
            if(!Application.isBatchMode){
                // 開いている Editor(共有)では終了しない。Play を止めて、次に備えて状態を戻す。
                EditorApplication.update-=Tick;
                SessionState.SetString(ArgumentsKey,string.Empty);
                started=false;
                EditorApplication.isPlaying=false;
                return;
            }
            EditorApplication.Exit(code);
        }
    }
}
