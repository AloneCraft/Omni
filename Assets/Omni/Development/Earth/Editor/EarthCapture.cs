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
            CloudsKey="EarthCapture.Clouds",PlayKey="EarthCapture.Play";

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
                EditorApplication.Exit(1);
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
            // 岩の区画は実行時に作って Scene BRG に登録する。登録した Renderer を描くには材質の sidecar が要るので、Scene を開いた直後に同期で用意する。
            if(!play){report.Append("brg ").Append(Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation()).Append('\n');}
            else{report.Append("brg state=").Append(Omni.BatchRendering.RadialSceneBatchRendererService.BackendState).Append(" residents=").Append(Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount).Append('\n');}
            started=true;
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
                Render();
                Save(pose.Name);
                report.Append(pose.Name).Append(timeout?" UNSETTLED":" settled")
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
                text.Append("tiles=").Append(scatter.TileCount).Append(" count=").Append(scatter.RockCount).Append(" vertices=").Append(scatter.VertexCount)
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
            orbit.SetPose(pose.Latitude,pose.Longitude,pose.AltitudeMeters,pose.Heading,pose.Pitch);
            stable=0;lastDrawn=-1;poseStart=now;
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
                EditorApplication.Exit(code);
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
