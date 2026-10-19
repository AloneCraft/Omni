using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Streaming;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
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
        private const double StepTimeoutSeconds=40,TotalTimeoutSeconds=900;
        // 周回の経路の時刻(秒)。全球、斜め、極、降下、低空、接地、上昇、遠景。
        private static readonly double[] NormalProbeTimes={0,22,45,60,80,98,110,121,142,168};
        // 診断の表示(-moonDebugViews): 全球と Tycho の近くを、通常・照明なし・法線・slice・N·L・視線で撮る。
        private static readonly double[] DebugProbeTimes={0,0,0,80,80,80};
        private static readonly int[] DebugProbeModes={1,6,7,1,6,7};
        // 地面の確認(-moonGround): 経路に依らず姿勢を固定して撮る(POM の有無・Radial の有無の比較用)。緯度・経度は Ground の近く、向きは 20°。
        private static readonly MoonWaypoint[] GroundPoses={
            new MoonWaypoint("stand8",0,-43.28,-11.38,1.7,20,8),
            new MoonWaypoint("crawl3",0,-43.28,-11.38,0.3,20,3),
            new MoonWaypoint("crouch15",0,-43.28,-11.38,1.0,20,15),
            new MoonWaypoint("look60",0,-43.28,-11.38,1.7,20,60),
            new MoonWaypoint("down85",0,-43.28,-11.38,1.7,20,85),
            new MoonWaypoint("hover25",0,-43.28,-11.38,5.0,20,25),
            new MoonWaypoint("flight10",0,-43.28,-11.38,30.0,20,10),
        };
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

        private static string ArgumentValue(string name){
            string[] arguments=Environment.GetCommandLineArgs();
            for(int i=0;i+1<arguments.Length;i++){if(arguments[i]==name){return arguments[i+1];}}
            return null;
        }

        private static bool HasArgument(string name){
            foreach(string argument in Environment.GetCommandLineArgs()){if(argument==name){return true;}}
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
                var foundSetup=UnityEngine.Object.FindFirstObjectByType<MoonStreamingSetup>();
                var foundTour=UnityEngine.Object.FindFirstObjectByType<MoonOrbitTour>();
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
                    return;
                }
                StreamingStats stats=setup.Streaming.Host.GetStats();
                PlanetHeightTerrainSource terrain=setup.Terrain;
                bool calm=stats.Pending==0&&stats.InFlightRequests==0&&terrain.LastNotReadyCells==0&&!tour.WaitingForTerrain;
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
            setup=UnityEngine.Object.FindFirstObjectByType<MoonStreamingSetup>();
            tour=UnityEngine.Object.FindFirstObjectByType<MoonOrbitTour>();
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
            if(ArgumentValue("-moonBackground")=="magenta"){camera.backgroundColor=new Color(1,0,1,1);}
            string pom=ArgumentValue("-moonPom");
            if(pom=="off"){setup.PomEnabled=false;}
            string depth=ArgumentValue("-moonPomDepth");
            if(!string.IsNullOrEmpty(depth)&&float.TryParse(depth,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float depthValue)){setup.PomDepth=depthValue;}
            if(ArgumentValue("-moonPomShadow")=="off"){setup.PomSelfShadow=false;}
            string steps=ArgumentValue("-moonPomSteps");
            if(!string.IsNullOrEmpty(steps)&&int.TryParse(steps,out int stepValue)){setup.PomSteps=stepValue;}
            if(ArgumentValue("-moonRadial")=="off"){
                var radial=camera.GetComponent<Omni.RadialCamera>();
                if(radial!=null){radial.enabled=false;}
            }
            target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32){name="MoonPlayCheck"};
            camera.targetTexture=target;
            tour.Paused=true;
            started=true;step=0;phase=Phase.Seek;totalStart=EditorApplication.timeSinceStartup;
            report.AppendLine("Moon play check  "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("source: "+setup.Streaming.Location+"  http="+setup.Streaming.IsHttp+"  simulated="+(setup.Streaming.Impaired!=null));
            report.AppendLine("graphics: "+SystemInfo.graphicsDeviceType+"  "+SystemInfo.graphicsDeviceName+"   tiles: "+(setup.TileCache!=null?(setup.TileCache.IsBc1?"BC1":"RGBA32"):"none"));
            return true;
        }

        private static void Capture(double seconds,bool timedOut){
            MoonWaypoint waypoint=manualPoses!=null?manualPoses[step]:MoonTourMath.Evaluate(MoonOrbitTour.Route,ProbeTimes[step],out _);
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
            report.AppendLine("  settle: "+seconds.ToString("0.00")+" s over "+frames+" frames"+(timedOut?"  ** TIMED OUT **":"")+"  waitingForTerrain="+tour.WaitingForTerrain);
            report.AppendLine("  cells: used="+terrain.UsedSlots+" drawn="+terrain.LastDrawnCells+" notReady="+terrain.LastNotReadyCells+" built="+terrain.BuiltCells+" fromHeightSource="+terrain.CellsFromHeightSource+
                " failed="+terrain.FailedCells+" unavailable="+terrain.UnavailableCells+" starved="+terrain.StarvedRequests);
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
            EditorApplication.Exit(code);
        }
    }
}
