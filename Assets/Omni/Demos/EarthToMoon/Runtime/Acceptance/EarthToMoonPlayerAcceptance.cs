using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// Player上で受入の証跡(計画書P11のWebGPU、P12のDX12)を取ります。起動引数(Windows: -e2-acceptance &lt;モード&gt; [-e2-output &lt;フォルダー&gt;])か
    /// URLのクエリ(WebGL: ?e2-acceptance=&lt;モード&gt;)があるときだけ動き、通常の再生には影響しません。モードはカンマ区切りで順に実行します。
    /// shots: 固定ショット(EarthToMoonShots.Ids)を表面LODの収束後に撮り、PNGと画素の統計(平均輝度、黒い画素の割合、NaN/Infの数)を残します。
    /// through: 最初から再生し、準備(Directorの待機)が終わってから本編の終わりまでのフレーム時間(p50/p95/p99/最大)を記録します。
    /// static: S3とS8で表面LODを収束させてから通常の更新予算へ戻し、静止した1000フレームのフレーム時間を記録します。
    /// descent: 診断用。月への降下を通常の速さで再生し、決めた本編時刻ごとに画面と月面LODの状態を残します(合否の判定はしません)。
    /// 結果(report.json、PNG)はWindowsでは出力フォルダーへ、WebGLではブラウザのglobalThis.earthToMoonArtifactsへ書き、最後にcomplete.jsonを書きます。
    /// フレーム時間を実際の負荷として測るため、実行中は垂直同期とフレーム数の制限を外します。
    /// </summary>
    public sealed class EarthToMoonPlayerAcceptance:MonoBehaviour{
        private const string LogPrefix="[EarthToMoon受入] ";
        /// <summary>撮影の待機中に使う表面LODの更新予算(ミリ秒)。Editorのshotと同じ値です。</summary>
        private const double ShotUpdateBudgetMilliseconds=40;
        private const double ShotMinimumWaitSeconds=4,ShotStableSeconds=5,ShotReadySeconds=2,ShotDeadlineSeconds=300;
        private const int StaticFrames=1000;
        private static readonly string[] StaticShots={"S3","S8"};

        private string m_Modes="";
        private string m_Output="";
        private Report m_Report;

        [Serializable]
        public sealed class FrameSummary{
            public string label="";
            public int frames;
            public double meanMs,p50Ms,p95Ms,p99Ms,maxMs;
            public int over16_7Ms,over20Ms;
            public int gpuSamples;
            public double gpuMeanMs=-1,gpuP95Ms=-1;
            public string note="";
        }

        [Serializable]
        public sealed class ShotSummary{
            public string id="";
            public bool surfaceReady;
            public string level="";
            public double waitedSeconds;
            public int width,height;
            public bool nanChecked;
            public int nanCount;
            public double meanLuminance;
            public double blackFraction;
            public string file="";
            /// <summary>撮ったときのカメラの地表からの高さ(メートル)。固定ショットは対象の天体の地表(描画と同じ高さの正本)、降下の記録は月の平均半径からです。</summary>
            public double altitudeMeters;
            /// <summary>降下の記録だけ: 前の撮影からの frame 数、平均の frame 時間(ms)、描画が細かくしたいのに Cell が無くて待った数(PlanetLayerSource.VisibleWaitingCells)の frame 平均と最大。</summary>
            public int frames;
            public double frameMsAverage,waitAverage;
            public int waitMax;
        }

        [Serializable]
        public sealed class Report{
            public string runId="";
            public string modes="";
            public string platform="";
            public string graphicsDeviceType="";
            public string graphicsDeviceName="";
            public string unityVersion="";
            public string qualityLevel="";
            public string renderPipeline="";
            /// <summary>診断用に切り替えた描画経路(e2-brg、e2-warp、e2-post、e2-ssao、e2-atmosphere)。空なら通常の経路です。</summary>
            public string variants="";
            public int screenWidth,screenHeight;
            public double firstFrameSeconds;
            public double totalAllocatedMegabytes,totalReservedMegabytes;
            public List<ShotSummary> shots=new List<ShotSummary>();
            /// <summary>降下の記録(descent)。診断用で、固定ショットの合否には含めません。</summary>
            public List<ShotSummary> descent=new List<ShotSummary>();
            public List<FrameSummary> frames=new List<FrameSummary>();
            public List<string> errors=new List<string>();
            /// <summary>地表のシェーダー(EarthSurfaceLit)が読むテクスチャと大気のLUTの実際の形式(WebGPUで補間できない形式を見分けるため)。</summary>
            public List<string> textureFormats=new List<string>();
            /// <summary>空の環境光(SkyViewの読み戻し)を更新した数と、有限でない値のため捨てた数です。</summary>
            public int skyAmbientUpdates,skyAmbientRejected;
            public bool completed;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch(){
            if(Application.isEditor){return;}
            string modes=ReadOption("e2-acceptance");
            if(string.IsNullOrEmpty(modes)){return;}
            var host=new GameObject("EarthToMoonPlayerAcceptance");
            DontDestroyOnLoad(host);
            var acceptance=host.AddComponent<EarthToMoonPlayerAcceptance>();
            acceptance.m_Modes=modes;
            acceptance.m_Output=ReadOption("e2-output");
        }

        private IEnumerator Start(){
            string runId=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",System.Globalization.CultureInfo.InvariantCulture);
            this.m_Report=new Report{
                runId=runId,modes=this.m_Modes,platform=Application.platform.ToString(),graphicsDeviceType=SystemInfo.graphicsDeviceType.ToString(),
                graphicsDeviceName=SystemInfo.graphicsDeviceName,unityVersion=Application.unityVersion,
                qualityLevel=QualitySettings.names[QualitySettings.GetQualityLevel()],firstFrameSeconds=Time.realtimeSinceStartupAsDouble
            };
            if(GraphicsSettings.currentRenderPipeline!=null){this.m_Report.renderPipeline=GraphicsSettings.currentRenderPipeline.name;}
            if(string.IsNullOrEmpty(this.m_Output)){this.m_Output=Path.Combine(Application.persistentDataPath,"EarthToMoonAcceptance",runId);}
            Application.logMessageReceived+=this.OnLog;
            Debug.Log(LogPrefix+"開始します。モード="+this.m_Modes+" 描画API="+this.m_Report.graphicsDeviceType+" 品質="+this.m_Report.qualityLevel+" 出力="+this.OutputLabel());
            // DirectorのStart(フレーム制御の適用と再生開始)が済んでから、垂直同期とフレーム数の制限を外します。
            yield return null;
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            FrameTimingManager.CaptureFrameTimings();
            this.ApplyDiagnosticVariants();
            var director=FindAnyObjectByType<EarthToMoonDirector>();
            if(director==null){this.Fail("EarthToMoonDirectorが見つかりません。");}
            else{
                foreach(string raw in this.m_Modes.Split(',')){
                    string mode=raw.Trim();
                    if(mode=="through"){yield return this.Through(director);}
                    else if(mode=="static"){yield return this.Static(director);}
                    else if(mode=="shots"){yield return this.Shots(director);}
                    else if(mode=="descent"){yield return this.Descent(director);}
                    else{this.Fail("未知のモードです: "+mode);}
                }
            }
            this.m_Report.screenWidth=Screen.width;this.m_Report.screenHeight=Screen.height;
            this.m_Report.skyAmbientUpdates=EarthToMoonAtmosphere.SkyAmbientUpdates;this.m_Report.skyAmbientRejected=EarthToMoonAtmosphere.SkyAmbientRejected;
            if(this.m_Report.skyAmbientRejected>0){this.Fail("空の環境光の読み戻しを"+this.m_Report.skyAmbientRejected+"回捨てました(有限でない値)。");}
            this.m_Report.totalAllocatedMegabytes=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()/1048576.0;
            this.m_Report.totalReservedMegabytes=UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong()/1048576.0;
            this.m_Report.completed=this.m_Report.errors.Count==0;
            Application.logMessageReceived-=this.OnLog;
            this.Publish("report.json",System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(this.m_Report,true)));
            string completed="false";
            int exitCode=1;
            if(this.m_Report.completed){completed="true";exitCode=0;}
            this.Publish("complete.json",System.Text.Encoding.UTF8.GetBytes("{\"runId\":\""+runId+"\",\"completed\":"+completed+"}"));
            Debug.Log(LogPrefix+"終了しました。成功="+this.m_Report.completed+" エラー="+this.m_Report.errors.Count+"件");
            if(Application.platform!=RuntimePlatform.WebGLPlayer){Application.Quit(exitCode);}
        }

        /// <summary>
        /// 診断用: 起動引数かURLのクエリで描画経路を切り替えます(e2-brg=0でScene BRGの代わりに通常のRenderer、e2-warp=0でRadialの写像なし、
        /// e2-post=0でポストエフェクトなし、e2-ssao=0でSSAOなし、e2-atmosphere=0で大気の合成なし、e2-cloudvolume=0/1で体積雲の切り替え、
        /// e2-atmdebug=Nで大気の合成の診断表示)。WebGPUで絵が崩れる層を、ビルドし直さずに切り分けるためです。
        /// </summary>
        private void ApplyDiagnosticVariants(){
            var applied=new List<string>();
            if(ReadOption("e2-brg")=="0"){Omni.BatchRendering.RadialSceneBatchRendererService.SetMode(Omni.BatchRendering.RadialSceneBatchBackendMode.Legacy);applied.Add("brg=0");}
            if(ReadOption("e2-warp")=="0"){RadialGlobalRenderSystem.WarpEnabled=false;applied.Add("warp=0");}
            if(ReadOption("e2-post")=="0"){
                foreach(Camera camera in Camera.allCameras){
                    var data=camera.GetComponent<UniversalAdditionalCameraData>();
                    if(data!=null){data.renderPostProcessing=false;}
                }
                applied.Add("post=0");
            }
            if(ReadOption("e2-ssao")=="0"){
                // Playerの実行中だけ、読み込まれているSSAOのRenderer featureを止めます(資産は保存されません)。
                int stopped=0;
                foreach(ScriptableRendererFeature feature in Resources.FindObjectsOfTypeAll<ScriptableRendererFeature>()){
                    if(feature.GetType().Name!="ScreenSpaceAmbientOcclusion"||!feature.isActive){continue;}
                    feature.SetActive(false);stopped++;
                }
                applied.Add("ssao=0("+stopped+")");
            }
            string cloudVolume=ReadOption("e2-cloudvolume");
            if(cloudVolume=="0"||cloudVolume=="1"){
                var atmosphere=FindAnyObjectByType<EarthToMoonAtmosphere>();
                if(atmosphere!=null){atmosphere.CloudVolume=cloudVolume=="1";}
                applied.Add("cloudvolume="+cloudVolume);
            }
            if(ReadOption("e2-atmosphere")=="0"){
                var atmosphere=FindAnyObjectByType<EarthToMoonAtmosphere>();
                if(atmosphere!=null){atmosphere.enabled=false;}
                applied.Add("atmosphere=0");
            }
            // 大気の合成の診断表示(Editorのatm-debugと同じ_AtmDebug。2=距離、3=空の判定、9=フロクセルなしなど)。
            // 月面の生成クレーターの診断表示(Editorのlunar-debugと同じ_E2LunarDebug。1=生成クレーターなし、2=段の重みの合計、3=月面座標の有効フラグ)。
            string lunarDebug=ReadOption("e2-lunardebug");
            if(!string.IsNullOrEmpty(lunarDebug)){
                Shader.SetGlobalFloat("_E2LunarDebug",float.Parse(lunarDebug,System.Globalization.CultureInfo.InvariantCulture));
                applied.Add("lunardebug="+lunarDebug);
            }
            string atmDebug=ReadOption("e2-atmdebug");
            if(!string.IsNullOrEmpty(atmDebug)){
                Shader.SetGlobalFloat("_AtmDebug",float.Parse(atmDebug,System.Globalization.CultureInfo.InvariantCulture));
                applied.Add("atmdebug="+atmDebug);
            }
            this.m_Report.variants=string.Join(",",applied);
            if(applied.Count>0){Debug.Log(LogPrefix+"診断用に描画経路を切り替えました: "+this.m_Report.variants);}
        }

        /// <summary>最初から再生し、準備の後から本編の終わりまでのフレーム時間を記録します。30秒ごとの区間の統計も残します。</summary>
        private IEnumerator Through(EarthToMoonDirector director){
            Debug.Log(LogPrefix+"通し再生を始めます(最初から再生し、準備の完了を待ちます)。");
            director.Replay();
            double started=Time.realtimeSinceStartupAsDouble;
            while(director.WarmingUp||!director.Playing){
                if(Time.realtimeSinceStartupAsDouble-started>EarthToMoonDirector.WarmupTimeoutSeconds+30){this.Fail("通し再生の準備が終わりません。");yield break;}
                yield return null;
            }
            Debug.Log(LogPrefix+"準備が終わりました("+(Time.realtimeSinceStartupAsDouble-started).ToString("F1")+"秒)。フレーム時間の記録を始めます。");
            var all=new List<double>(65536);var gpu=new List<double>(65536);
            var window=new List<double>();var windowGpu=new List<double>();
            double windowStart=0;
            double deadline=Time.realtimeSinceStartupAsDouble+director.Duration*4+120;
            yield return null;
            while(!director.Free&&director.TimeSeconds<director.Duration-0.05){
                if(Time.realtimeSinceStartupAsDouble>deadline){this.Fail("通し再生が期限内に終わりません(本編時刻"+director.TimeSeconds.ToString("F1")+"秒)。");break;}
                double ms=Time.unscaledDeltaTime*1000.0;
                all.Add(ms);window.Add(ms);
                double gpuMs=ReadGpuMilliseconds();
                if(gpuMs>0){gpu.Add(gpuMs);windowGpu.Add(gpuMs);}
                if(director.TimeSeconds>=windowStart+30){
                    this.m_Report.frames.Add(Summarize("through "+windowStart.ToString("F0")+"-"+(windowStart+30).ToString("F0")+"s",window,windowGpu));
                    window.Clear();windowGpu.Clear();windowStart+=30;
                }
                yield return null;
            }
            if(window.Count>0){this.m_Report.frames.Add(Summarize("through "+windowStart.ToString("F0")+"s-end",window,windowGpu));}
            var total=Summarize("through",all,gpu);
            this.m_Report.frames.Add(total);
            Debug.Log(LogPrefix+"通し再生: "+Describe(total));
        }

        /// <summary>S3とS8で、収束後に通常の更新予算へ戻してから静止した1000フレームを記録します。</summary>
        private IEnumerator Static(EarthToMoonDirector director){
            // 既定はS3とS8です。e2-static=C1,S1のように指定すると、そのショットで測ります(体積雲の費用の比較などに使います)。
            string[] ids=StaticShots;
            string custom=ReadOption("e2-static");
            if(!string.IsNullOrEmpty(custom)){ids=custom.Split(',');}
            foreach(string id in ids){
                var shot=new ShotSummary{id=id};
                yield return this.Converge(director,id,shot);
                // 通常の予算で2秒おいてから測ります(撮影用の予算と補間なしの細分化は収束の待機だけに使います)。
                double settle=Time.realtimeSinceStartupAsDouble+2;
                while(Time.realtimeSinceStartupAsDouble<settle){yield return null;}
                var frames=new List<double>();var gpu=new List<double>();
                for(int i=0;i<StaticFrames;i++){
                    yield return null;
                    frames.Add(Time.unscaledDeltaTime*1000.0);
                    double gpuMs=ReadGpuMilliseconds();
                    if(gpuMs>0){gpu.Add(gpuMs);}
                }
                var summary=Summarize("static "+id,frames,gpu);
                summary.note="surfaceReady="+shot.surfaceReady+" level="+shot.level;
                this.m_Report.frames.Add(summary);
                Debug.Log(LogPrefix+"静止"+id+": "+Describe(summary));
            }
        }

        /// <summary>
        /// 月への降下で画面を撮る本編時刻(秒)の既定値です。降下は265〜343秒で、296〜312秒に高度が約440kmから1.6kmまで下がります。
        /// e2-descent=&lt;開始&gt;:&lt;終了&gt;:&lt;刻み&gt; で変えられます。
        /// </summary>
        private static readonly double[] DefaultDescentTimes={270,285,294,297,300,302,304,306,308,310,312,315,320,328,336};

        /// <summary>e2-descentの指定か既定値の、降下で画面を撮る本編時刻(秒)です。</summary>
        private static double[] DescentTimes(){
            string text=ReadOption("e2-descent");
            if(string.IsNullOrEmpty(text)){return DefaultDescentTimes;}
            string[] parts=text.Split(':');
            string usage="e2-descentは<開始>:<終了>:<刻み>(開始は230秒以上、撮る数は400以下)です: "+text;
            if(parts.Length!=3){throw new ArgumentException(usage);}
            var culture=System.Globalization.CultureInfo.InvariantCulture;
            double start=double.Parse(parts[0],culture),end=double.Parse(parts[1],culture),step=double.Parse(parts[2],culture);
            if(!(start>=230)||!(end>=start)||!(step>0)||(end-start)/step>400){throw new ArgumentException(usage);}
            var times=new List<double>();
            for(double t=start;t<=end+1e-9;t+=step){times.Add(t);}
            return times.ToArray();
        }

        /// <summary>
        /// 診断用(e2-acceptance=descent): 月への降下を本編230秒から通常の速さで再生し、決めた本編時刻ごとに画面を撮ります。
        /// 固定ショット(表面LODの収束を待って撮る)と違い、再生中に利用者が見る細分化の途中の絵を残します。
        /// 撮影で再生が止まらないように、画面は読み取ってテクスチャで持ち、PNGへの変換は降下の後にまとめて行います。
        /// </summary>
        private IEnumerator Descent(EarthToMoonDirector director){
            var moon=FindAnyObjectByType<EarthToMoonMoonSurface>();
            // e2-prefetch=0 で、台本の先読み(EarthToMoonDirector.UpdatePrefetch)を止めて比べる。
            director.PrefetchDisabled=ReadOption("e2-prefetch")=="0";
            if(director.PrefetchDisabled){this.m_Report.variants=string.IsNullOrEmpty(this.m_Report.variants)?"prefetch=0":this.m_Report.variants+",prefetch=0";}
            director.Seek(230);
            director.TogglePause();
            var frames=new List<(string id,Texture2D image)>();
            try{
                double deadline=Time.realtimeSinceStartupAsDouble+300;
                int count=0,waitMax=0;double frameMs=0;long waitSum=0;
                foreach(double time in DescentTimes()){
                    while(director.TimeSeconds<time){
                        if(Time.realtimeSinceStartupAsDouble>deadline||director.Free||!director.Playing){this.Fail("降下の再生が"+time.ToString("F0")+"秒に届きません(本編時刻"+director.TimeSeconds.ToString("F1")+"秒)。");yield break;}
                        yield return null;
                        int waiting=moon!=null&&moon.Terrain!=null?moon.Terrain.VisibleWaitingCells:0;
                        count++;frameMs+=Time.unscaledDeltaTime*1000.0;waitSum+=waiting;waitMax=Math.Max(waitMax,waiting);
                    }
                    yield return new WaitForEndOfFrame();
                    string id="D"+time.ToString("F1",System.Globalization.CultureInfo.InvariantCulture).Replace(".0","");
                    var shot=new ShotSummary{id=id,file=id+".screen.png"};
                    if(moon!=null&&moon.Terrain!=null){
                        var lod=moon.Diagnostics;
                        shot.level="L"+lod.DeepestLevel+" Cell="+lod.DrawnCells+" 未準備="+lod.NotReadyCells;
                    }
                    shot.altitudeMeters=director.Altitude;
                    shot.frames=count;shot.frameMsAverage=count>0?frameMs/count:0;shot.waitAverage=count>0?(double)waitSum/count:0;shot.waitMax=waitMax;
                    count=0;waitMax=0;frameMs=0;waitSum=0;
                    frames.Add((id,ScreenCapture.CaptureScreenshotAsTexture()));
                    this.m_Report.descent.Add(shot);
                    Debug.Log(LogPrefix+"降下"+id+": 本編時刻="+director.TimeSeconds.ToString("F2")+"秒 高度="+(director.Altitude/1000).ToString("F2")+"km 月面LOD="+shot.level);
                }
            }finally{
                foreach(var frame in frames){
                    try{this.Publish(frame.id+".screen.png",frame.image.EncodeToPNG());}
                    finally{Destroy(frame.image);}
                }
            }
        }

        /// <summary>固定ショットを順に撮ります。</summary>
        private IEnumerator Shots(EarthToMoonDirector director){
            this.DescribeTextureFormats();
            // 既定は受入の固定ショットです。e2-shots=M1,M2のように指定すると、そのショットだけを撮ります(月への降下の確認などに使います)。
            string[] ids=EarthToMoonShots.Ids;
            string custom=ReadOption("e2-shots");
            if(!string.IsNullOrEmpty(custom)){ids=custom.Split(',');}
            foreach(string id in ids){
                var shot=new ShotSummary{id=id};
                yield return this.Converge(director,id,shot);
                yield return null;
                yield return this.Capture(director.RenderCamera,shot);
                // 画面そのもの(実際に表示されたフレーム、HUDとポストエフェクトの後)も残します。camera.Renderでテクスチャへ描いた画像には
                // 出ないが画面には出る不具合(画素の点状のノイズなど)を見分けるためです。WebGLでは使えないので省きます。
                if(Application.platform!=RuntimePlatform.WebGLPlayer){
                    yield return new WaitForEndOfFrame();
                    Texture2D screen=ScreenCapture.CaptureScreenshotAsTexture();
                    try{this.Publish(shot.id+".screen.png",screen.EncodeToPNG());}
                    finally{Destroy(screen);}
                }
                shot.altitudeMeters=SurfaceClearance(director,id);
                this.m_Report.shots.Add(shot);
                Debug.Log(LogPrefix+"ショット"+id+": 地表からの高さ="+shot.altitudeMeters.ToString("F2")+"m 収束="+shot.surfaceReady+" "+shot.level+" 待ち"+shot.waitedSeconds.ToString("F1")+"秒 平均輝度="+shot.meanLuminance.ToString("F4")+" 黒画素="+(shot.blackFraction*100).ToString("F2")+"% NaN/Inf="+shot.nanCount+"(検査="+shot.nanChecked+")");
            }
        }

        /// <summary>カメラの、ショットの対象の天体の地表(描画と同じ高さの正本)からの高さ(メートル)です。</summary>
        private static double SurfaceClearance(EarthToMoonDirector director,string id){
            L.Vector3 position=director.CameraPose.LocalPosition;
            if(EarthToMoonShots.OnMoon(id)){
                var moon=FindAnyObjectByType<EarthToMoonMoonSurface>();
                if(moon!=null){return moon.GetSurfaceClearanceMeters(position);}
                return 0;
            }
            var earth=FindAnyObjectByType<EarthToMoonEarthSurface>();
            if(earth!=null){return earth.GetSurfaceClearanceMeters(position);}
            return 0;
        }

        /// <summary>
        /// ショットの姿勢へ置き、対象の天体の表面LODが落ち着くまで待ちます(Editorのshotと同じ条件)。待機中だけ更新予算を上げ、補間なしで細分化を重ねます。
        /// 作業段階がidleで要求階層に達したか、葉の数が5秒変わらない状態が2秒続けば収束とみなします。期限(300秒)を過ぎたら未収束として記録します。
        /// </summary>
        private IEnumerator Converge(EarthToMoonDirector director,string id,ShotSummary shot){
            L.Vector3 position;Quaternion rotation;double time;
            try{EarthToMoonShots.Resolve(id,out position,out rotation,out time);}
            catch(Exception e){this.Fail("ショット"+id+"の姿勢を決められません: "+e.Message);yield break;}
            director.Seek(time);
            director.PlaceFree(position,rotation);
            var earth=FindAnyObjectByType<EarthToMoonEarthSurface>();
            var moon=FindAnyObjectByType<EarthToMoonMoonSurface>();
            bool onMoon=EarthToMoonShots.OnMoon(id)&&moon!=null;
            if(onMoon){
                moon.OverrideUpdateBudget(ShotUpdateBudgetMilliseconds);
            }else if(earth!=null){
                earth.OverrideUpdateBudget(ShotUpdateBudgetMilliseconds);
            }
            double start=Time.realtimeSinceStartupAsDouble;
            double leavesSince=start,readySince=-1;
            int lastLeaves=-1;
            bool expired=false;
            try{
                while(true){
                    yield return null;
                    double now=Time.realtimeSinceStartupAsDouble;
                    bool ready=true;
                    // 地球・月ともVGの地形。選ばれたCellがすべて描けて作っているCellが無い状態が、ShotStableSeconds続けば収束とみなします。
                    EarthToMoonTerrainDiagnostics terrain=default;bool hasTerrain=false;
                    if(onMoon){terrain=moon.Diagnostics;hasTerrain=true;}
                    else if(earth!=null){terrain=earth.Diagnostics;hasTerrain=true;}
                    if(hasTerrain){
                        if(terrain.DrawnCells!=lastLeaves){lastLeaves=terrain.DrawnCells;leavesSince=now;}
                        ready=terrain.IsSettled&&now-leavesSince>=ShotStableSeconds;
                        shot.level="L"+terrain.DeepestLevel+" Cell="+terrain.DrawnCells+" 未準備="+terrain.NotReadyCells;
                    }
                    if(!ready){readySince=-1;}
                    else if(readySince<0){readySince=now;}
                    if(now-start>ShotDeadlineSeconds){expired=true;break;}
                    if(readySince>=0&&now-readySince>=ShotReadySeconds&&now-start>=ShotMinimumWaitSeconds){break;}
                }
            }finally{
                if(earth!=null){earth.OverrideUpdateBudget(null);}
                if(moon!=null){moon.OverrideUpdateBudget(null);}
            }
            shot.surfaceReady=!expired;
            shot.waitedSeconds=Time.realtimeSinceStartupAsDouble-start;
            if(expired){Debug.LogWarning(LogPrefix+"ショット"+id+"は期限までに表面LODが収束しませんでした("+shot.level+")。");}
        }

        /// <summary>
        /// Main Cameraを画面外の半精度浮動小数のテクスチャへ描き、非同期の読み戻し(AsyncGPUReadback)で線形の値を読んで、
        /// PNGと画素の統計(NaN/Infの数を含む)を残します。WebGPUはReadPixelsのような同期の読み戻しに対応しないため、全環境で非同期に読みます。
        /// </summary>
        private IEnumerator Capture(Camera camera,ShotSummary shot){
            int width=1920,height=1080;
            if(Application.platform==RuntimePlatform.WebGLPlayer){width=1280;height=720;}
            var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="EarthToMoonAcceptance"};
            RenderTexture previousTarget=camera.targetTexture;
            try{
                camera.targetTexture=target;
                try{camera.Render();}finally{camera.targetTexture=previousTarget;}
                AsyncGPUReadbackRequest request=AsyncGPUReadback.Request(target,0,TextureFormat.RGBAHalf);
                double deadline=Time.realtimeSinceStartupAsDouble+30;
                while(!request.done){
                    if(Time.realtimeSinceStartupAsDouble>deadline){this.Fail("ショット"+shot.id+"の読み戻しが30秒で終わりません。");yield break;}
                    yield return null;
                }
                if(request.hasError){this.Fail("ショット"+shot.id+"の読み戻しに失敗しました。");yield break;}
                var raw=request.GetData<ushort>();
                var pixels=new Color[width*height];
                for(int i=0;i<pixels.Length;i++){
                    int j=i*4;
                    pixels[i]=new Color(Mathf.HalfToFloat(raw[j]),Mathf.HalfToFloat(raw[j+1]),Mathf.HalfToFloat(raw[j+2]),Mathf.HalfToFloat(raw[j+3]));
                }
                var encoded=new Color32[pixels.Length];
                ImageStatistics statistics=MeasureImage(pixels,true,encoded);
                var png=new Texture2D(width,height,TextureFormat.RGBA32,false);
                try{
                    png.SetPixels32(encoded);png.Apply(false);
                    shot.width=width;shot.height=height;shot.nanChecked=true;shot.nanCount=statistics.NonFinite;
                    shot.meanLuminance=statistics.MeanLuminance;shot.blackFraction=statistics.BlackFraction;
                    shot.file=shot.id+".png";
                    this.Publish(shot.file,png.EncodeToPNG());
                }finally{
                    Destroy(png);
                }
                if(statistics.NonFinite>0){this.Fail("ショット"+shot.id+"にNaN/Infの画素が"+statistics.NonFinite+"個あります。");}
            }finally{
                target.Release();Destroy(target);
            }
        }

        /// <summary>
        /// 地表のシェーダーの材質が持つテクスチャと、大気のLUT(global)の形式を記録します。WebGPUは32bit浮動小数などを補間できない種類として束ね、
        /// 補間付きのサンプラーで読むシェーダーのパイプライン作成を拒否するため、どのテクスチャが該当するかをPlayerで確かめます。
        /// </summary>
        private void DescribeTextureFormats(){
            var seen=new HashSet<Material>();
            foreach(Renderer renderer in FindObjectsByType<Renderer>(FindObjectsInactive.Include)){
                foreach(Material material in renderer.sharedMaterials){
                    if(material==null||material.shader==null||!material.shader.name.Contains("EarthSurfaceLit")||!seen.Add(material)){continue;}
                    foreach(string property in material.GetTexturePropertyNames()){
                        Texture texture=material.GetTexture(property);
                        if(texture==null){continue;}
                        this.m_Report.textureFormats.Add(material.name+"."+property+"="+texture.graphicsFormat+" "+texture.width+"x"+texture.height);
                    }
                }
            }
            foreach(string name in new[]{"_E2TransmittanceLut","_E2SkyViewLut","_E2MultiScatteringLut","_E2CloudMap"}){
                Texture texture=Shader.GetGlobalTexture(name);
                if(texture!=null){this.m_Report.textureFormats.Add("global."+name+"="+texture.graphicsFormat+" "+texture.width+"x"+texture.height);}
            }
            Debug.Log(LogPrefix+"地表が読むテクスチャの形式: "+string.Join(", ",this.m_Report.textureFormats));
        }

        public struct ImageStatistics{
            public int NonFinite;
            public double MeanLuminance;
            public double BlackFraction;
        }

        /// <summary>
        /// 画素の統計を求め、PNG用の8bit sRGBへ変換します。linearなら入力は線形の値(半精度の読み戻し)、そうでなければsRGBで符号化済みの値です。
        /// 平均輝度はsRGBで符号化した値のRec.709輝度の平均、黒い画素はRGBのすべてが2/255未満の画素、NaN/Infの画素は黒として書きます。
        /// </summary>
        public static ImageStatistics MeasureImage(Color[] pixels,bool linear,Color32[] encoded){
            var result=new ImageStatistics();
            if(pixels==null||pixels.Length==0){return result;}
            double luminance=0;
            int black=0;
            for(int i=0;i<pixels.Length;i++){
                Color c=pixels[i];
                if(!IsFinite(c.r)||!IsFinite(c.g)||!IsFinite(c.b)){
                    result.NonFinite++;black++;
                    encoded[i]=new Color32(0,0,0,255);
                    continue;
                }
                float r=Mathf.Clamp01(c.r),g=Mathf.Clamp01(c.g),b=Mathf.Clamp01(c.b);
                if(linear){r=Mathf.LinearToGammaSpace(r);g=Mathf.LinearToGammaSpace(g);b=Mathf.LinearToGammaSpace(b);}
                encoded[i]=new Color32((byte)Mathf.RoundToInt(r*255),(byte)Mathf.RoundToInt(g*255),(byte)Mathf.RoundToInt(b*255),255);
                luminance+=0.2126*r+0.7152*g+0.0722*b;
                if(r<2f/255&&g<2f/255&&b<2f/255){black++;}
            }
            result.MeanLuminance=luminance/pixels.Length;
            result.BlackFraction=(double)black/pixels.Length;
            return result;
        }

        private static bool IsFinite(float value){return !float.IsNaN(value)&&!float.IsInfinity(value);}

        /// <summary>フレーム時間(ミリ秒)の統計です。百分位は最近傍順位(ceil(p·N)番目)で、GPU時間は取れたフレームだけで求めます。</summary>
        public static FrameSummary Summarize(string label,List<double> frames,List<double> gpu){
            var summary=new FrameSummary{label=label,frames=frames.Count};
            if(frames.Count>0){
                var sorted=frames.ToArray();Array.Sort(sorted);
                double sum=0;
                foreach(double value in sorted){
                    sum+=value;
                    if(value>16.7){summary.over16_7Ms++;}
                    if(value>20){summary.over20Ms++;}
                }
                summary.meanMs=sum/sorted.Length;
                summary.p50Ms=Percentile(sorted,0.50);summary.p95Ms=Percentile(sorted,0.95);summary.p99Ms=Percentile(sorted,0.99);
                summary.maxMs=sorted[sorted.Length-1];
            }
            summary.gpuSamples=gpu.Count;
            if(gpu.Count>0){
                var sortedGpu=gpu.ToArray();Array.Sort(sortedGpu);
                double sum=0;
                foreach(double value in sortedGpu){sum+=value;}
                summary.gpuMeanMs=sum/sortedGpu.Length;
                summary.gpuP95Ms=Percentile(sortedGpu,0.95);
            }
            return summary;
        }

        /// <summary>昇順に並んだ値の最近傍順位の百分位(ceil(p·N)番目、1始まり)です。</summary>
        public static double Percentile(double[] sorted,double fraction){
            if(sorted==null||sorted.Length==0){return 0;}
            int rank=(int)Math.Ceiling(fraction*sorted.Length);
            if(rank<1){rank=1;}
            if(rank>sorted.Length){rank=sorted.Length;}
            return sorted[rank-1];
        }

        private static string Describe(FrameSummary s){
            string text=s.frames+"フレーム 平均"+s.meanMs.ToString("F2")+"ms p95="+s.p95Ms.ToString("F2")+"ms p99="+s.p99Ms.ToString("F2")+"ms 最大"+s.maxMs.ToString("F1")+"ms 20ms超="+s.over20Ms;
            if(s.gpuSamples>0){text+=" GPU平均"+s.gpuMeanMs.ToString("F2")+"ms GPU p95="+s.gpuP95Ms.ToString("F2")+"ms";}
            return text;
        }

        /// <summary>直近のフレームのGPU時間(ミリ秒)です。FrameTimingManagerが使えない環境では0を返します。</summary>
        private static double ReadGpuMilliseconds(){
            FrameTimingManager.CaptureFrameTimings();
            if(FrameTimingManager.GetLatestTimings(1,s_Timings)<1){return 0;}
            return s_Timings[0].gpuFrameTime;
        }
        /// <summary>計測中に毎フレーム確保しないよう使い回します(GCの割り込みがフレーム時間に混ざるため)。</summary>
        private static readonly FrameTiming[] s_Timings=new FrameTiming[1];

        private void OnLog(string condition,string stackTrace,LogType type){
            if(type!=LogType.Error&&type!=LogType.Exception&&type!=LogType.Assert){return;}
            if(condition.StartsWith(LogPrefix,StringComparison.Ordinal)){return;}
            if(this.m_Report.errors.Count<50){this.m_Report.errors.Add(type+": "+condition);}
        }

        private void Fail(string message){
            this.m_Report.errors.Add(message);
            Debug.LogError(LogPrefix+message);
        }

        private string OutputLabel(){
            if(Application.platform==RuntimePlatform.WebGLPlayer){return "ブラウザ(globalThis.earthToMoonArtifacts)";}
            return this.m_Output;
        }

        private void Publish(string name,byte[] bytes){
            if(Application.platform==RuntimePlatform.WebGLPlayer){
                PublishToBrowser(name,Convert.ToBase64String(bytes));
                return;
            }
            Directory.CreateDirectory(this.m_Output);
            File.WriteAllBytes(Path.Combine(this.m_Output,name),bytes);
        }

#if UNITY_WEBGL&&!UNITY_EDITOR
        [DllImport("__Internal")]private static extern void EarthToMoonPublishArtifact(string name,string base64Content);
        private static void PublishToBrowser(string name,string base64Content){EarthToMoonPublishArtifact(name,base64Content);}
#else
        private static void PublishToBrowser(string name,string base64Content){throw new PlatformNotSupportedException("ブラウザへの証跡の書き出しはWebGLだけで使えます。");}
#endif

        /// <summary>起動引数(-名前 値)か、WebGLではURLのクエリ(名前=値)から値を読みます。</summary>
        private static string ReadOption(string name){
            if(Application.platform==RuntimePlatform.WebGLPlayer){
                string url=Application.absoluteURL??"";
                int question=url.IndexOf('?');
                if(question<0){return "";}
                string query=url.Substring(question+1);
                int hash=query.IndexOf('#');
                if(hash>=0){query=query.Substring(0,hash);}
                foreach(string pair in query.Split('&')){
                    int equals=pair.IndexOf('=');
                    if(equals<0){continue;}
                    if(Uri.UnescapeDataString(pair.Substring(0,equals))==name){return Uri.UnescapeDataString(pair.Substring(equals+1));}
                }
                return "";
            }
            string[] args=Environment.GetCommandLineArgs();
            for(int i=0;i<args.Length-1;i++){
                if(args[i]=="-"+name){return args[i+1];}
            }
            return "";
        }
    }
}
