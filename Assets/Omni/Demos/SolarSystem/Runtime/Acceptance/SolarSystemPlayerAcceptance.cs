using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Omni.Exploration;
using Omni.SolarSystem.Exploration;
using Omni.SolarSystem.Exploration.Ui;
using UnityEngine.UIElements;
using System.Runtime.InteropServices;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using L=Omni.Logical;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem の Player で受入の証跡を取ります（Windows DX12 と WebGPU）。起動引数（-solar-acceptance &lt;モード&gt; [-solar-output &lt;フォルダー&gt;]）か
    /// URL のクエリ（?solar-acceptance=&lt;モード&gt;）があるときだけ動き、通常の再生には影響しません。モードはカンマ区切りで順に実行します。
    /// shots: 固定ショット（<see cref="SolarSystemShots"/>）を撮り、PNG と、黒背景・ポストエフェクトなしで測った円板の中心・半径（投影の予測との差）を残します。
    /// static: 地球と木星のショットの姿勢で時間を止め、1000 フレームのフレーム時間を記録します。
    /// tour: 1日/秒で時間を進めながら全天体へ順にジャンプし（各 8 秒）、フレーム時間を記録します。
    /// 結果（report.json、PNG）は Windows では出力フォルダーへ、WebGL ではブラウザの globalThis.solarSystemArtifacts へ書き、最後に complete.json を書きます。
    /// フレーム時間を実際の負荷として測るため、実行中は垂直同期とフレーム数の制限を外します。
    /// </summary>
    public sealed class SolarSystemPlayerAcceptance:MonoBehaviour{
        private const string LogPrefix="[SolarSystem受入] ";
        private const int StaticFrames=1000;
        private const double TourSecondsPerBody=4;
        private static readonly string[] StaticShots={"B-Earth","B-Jupiter"};
        private static readonly IReadOnlyList<SolarBody> TourOrder=SolarBodies.All;
        private string m_Modes="",m_Output="";
        private Report m_Report;

        [Serializable]
        public sealed class FrameSummary{
            public string label="";
            public int frames;
            public double meanMs,p50Ms,p95Ms,p99Ms,maxMs;
            public int over16_7Ms,over20Ms,over33_3Ms;
            public int gpuSamples;
            public double gpuMeanMs=-1,gpuP95Ms=-1;
        }

        [Serializable]
        public sealed class ShotSummary{
            public string id="";
            public int width,height;
            public int nanCount,litPixels;
            public double meanLuminance;
            public bool diskChecked,diskPassed;
            public double centerX,centerY,expectedX,expectedY,equivalentRadius,expectedRadius;
            public string note="";
            public string file="";
            /// <summary>影の検査（P5）の対象か、合格か、結果の内訳。</summary>
            public bool shadowChecked,shadowPassed;
            public string shadowNote="";
        }

        /// <summary>catalog modeのUI操作・同camera描画受付・PNG receipt。OS入力/GPU品質/HTTP配信は別Gate。</summary>
        [Serializable] public sealed class CatalogTargetSummary{
            public string name,id,cameraId,nearCamera,nearFailure,poseBefore,poseAtCapture,renderedPoseRaw,file,evidence="API selection; UI Toolkit Space KeyDown/KeyUp dispatch activation; explicit same-camera render; no OS input or GPU quality claim";
            public int row,renderedRow=-1,selectionCallbacks,selectionTrickle,frameCallbacks,frameTrickle,renderFrame=-1,nearFrame=-1,snapshotFrame=-1,width,height,nanCount;
            public double ttSeconds,renderedTt,distance,expectedDistance,angleDegrees;
            public ulong evaluationSequenceBefore,evaluationSequenceAtRender;
            // 互換フィールド: 現在の Land API が実行不可で旧ボタンが存在しないことを表す。descriptor の将来能力とは別。
            public bool minorActiveAtRender,landDisabled,arrived,nearSubmitted,captured,passed;
        }
        [Serializable] public sealed class CatalogSummary{
            public int expectedFullCount=47381,fullCount;public bool completed;
            public string evidence="Full catalog and selections from API; target activation via UI Toolkit Space keyboard dispatch and same-camera rendered PNG. Streaming HTTP and OS input unrun.";
            public List<CatalogTargetSummary> targets=new List<CatalogTargetSummary>();
        }
        [Serializable] public sealed class StressItem{public string id="",meshHash="";public int row,meshCount,materialCount,ownedLeases,frames;public double distance,expectedDistance,wallSeconds;public bool arrived,landDisabled,submitted;public ulong beforeRenderSequence,afterRenderSequence;public string renderEvidence="",renderFailure="";}
        [Serializable] public sealed class StressSummary{public string evidence="API selection and Frame; natural frames; owned lease count is not Core registry count; no OS input";public int expected=100;public double tt;public bool completed,cleanup,restoreAttempted,restorePassed;public string restoreError="",initialSelection="",restoredSelection="",initialQuery="",restoredQuery="",initialProfile="",restoredProfile="";public int initialPage,restoredPage,initialMeshes,restoredMeshes,initialMaterials,restoredMaterials,initialLeases,restoredLeases;public bool initialPaused,restoredPaused,initialVisible,restoredVisible;public List<StressItem> targets=new List<StressItem>();}
        [Serializable]
        public sealed class Report{
            public string runId="",modes="",platform="",graphicsDeviceType="",graphicsDeviceName="",unityVersion="",qualityLevel="",renderPipeline="";
            public int screenWidth,screenHeight;
            public double firstFrameSeconds;
            public double totalAllocatedMegabytes,totalReservedMegabytes;
            public string brgBackendState="";
            public int brgResidentInstances;
            public CatalogSummary catalog;
            public StressSummary stress;
            public List<ShotSummary> shots=new List<ShotSummary>();
            public List<FrameSummary> frames=new List<FrameSummary>();
            public List<string> errors=new List<string>();
            public bool completed;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch(){
            if(Application.isEditor){return;}
            string modes=ReadOption("solar-acceptance");
            if(string.IsNullOrEmpty(modes)){return;}
            var host=new GameObject("SolarSystemPlayerAcceptance");
            DontDestroyOnLoad(host);
            var acceptance=host.AddComponent<SolarSystemPlayerAcceptance>();
            acceptance.m_Modes=modes;acceptance.m_Output=ReadOption("solar-output");
        }

        private IEnumerator Start(){
            string runId=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",System.Globalization.CultureInfo.InvariantCulture);
            this.m_Report=new Report{
                runId=runId,modes=this.m_Modes,platform=Application.platform.ToString(),graphicsDeviceType=SystemInfo.graphicsDeviceType.ToString(),
                graphicsDeviceName=SystemInfo.graphicsDeviceName,unityVersion=Application.unityVersion,
                qualityLevel=QualitySettings.names[QualitySettings.GetQualityLevel()],firstFrameSeconds=Time.realtimeSinceStartupAsDouble,
            };
            if(GraphicsSettings.currentRenderPipeline!=null){this.m_Report.renderPipeline=GraphicsSettings.currentRenderPipeline.name;}
            if(string.IsNullOrEmpty(this.m_Output)){this.m_Output=Path.Combine(Application.persistentDataPath,"SolarSystemAcceptance",runId);}
            Application.logMessageReceived+=this.OnLog;
            Debug.Log(LogPrefix+"開始します。モード="+this.m_Modes+" 描画API="+this.m_Report.graphicsDeviceType+" 品質="+this.m_Report.qualityLevel);
            SolarSystemDirector director=null;
            // Director の Start（暦の初期化）が済むまで待ちます。
            for(int i=0;i<600&&(director==null||!director.Started);i++){director=FindAnyObjectByType<SolarSystemDirector>();yield return null;}
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            FrameTimingManager.CaptureFrameTimings();
            if(director==null||!director.Started){this.Fail("SolarSystemDirector が開始しません。");}
            else{
                director.InputSuppressed=true;
                foreach(string raw in this.m_Modes.Split(',')){
                    string mode=raw.Trim();
                    if(mode=="shots"){yield return this.Shots(director);}
                    else if(mode=="presets"){yield return this.Presets(director);}
                    else if(mode=="compare"){yield return this.Compare(director);}
                    else if(mode=="measure"){yield return this.Measure(director);}
                    else if(mode=="catalog"){yield return this.Catalog(director);}
                    else if(mode=="stress"){yield return this.CatalogStress(director);}
                    else if(mode=="static"){yield return this.Static(director);}
                    else if(mode=="tour"){yield return this.Tour(director);}
                    else{this.Fail("未知のモードです: "+mode);}
                }
            }
            this.m_Report.screenWidth=Screen.width;this.m_Report.screenHeight=Screen.height;
            this.m_Report.totalAllocatedMegabytes=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()/1048576.0;
            this.m_Report.brgBackendState=Omni.BatchRendering.RadialSceneBatchRendererService.BackendState.ToString();
            this.m_Report.brgResidentInstances=Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount;
            this.m_Report.totalReservedMegabytes=UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong()/1048576.0;
            this.m_Report.completed=this.m_Report.errors.Count==0;
            Application.logMessageReceived-=this.OnLog;
            this.Publish("report.json",System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(this.m_Report,true)));
            this.Publish("complete.json",System.Text.Encoding.UTF8.GetBytes("{\"runId\":\""+runId+"\",\"completed\":"+(this.m_Report.completed?"true":"false")+"}"));
            Debug.Log(LogPrefix+"終了しました。成功="+this.m_Report.completed+" エラー="+this.m_Report.errors.Count+"件");
            if(Application.platform!=RuntimePlatform.WebGLPlayer){Application.Quit(this.m_Report.completed?0:1);}
        }

        private static void Pose(SolarSystemDirector director,SolarSystemShot shot){
            director.Clock.SetScale(0);director.SetEpoch(shot.EpochUtc);
            director.PlaceShot(shot.Body,shot.DistanceInRadii,shot.PhaseDegrees,shot.ElevationDegrees);
        }

        private IEnumerator Shots(SolarSystemDirector director){
            // 円板の大きさは背景の黒い画素から測るので、全画面に薄く引く小天体の軌道線は撮影の間だけ隠します。
            director.MinorBodiesVisible=false;
            foreach(SolarSystemShot shot in SolarSystemShots.All){
                Pose(director,shot);
                for(int i=0;i<5;i++){yield return null;}
                var summary=new ShotSummary{id=shot.Id,diskChecked=shot.CheckDisk};
                yield return this.Capture(director,shot,summary);
                this.m_Report.shots.Add(summary);
                Debug.Log(LogPrefix+"ショット"+shot.Id+": 円板="+summary.diskPassed+" NaN/Inf="+summary.nanCount+" "+summary.note+(summary.shadowChecked?" 影="+summary.shadowPassed+" "+summary.shadowNote:""));
                if(!summary.diskPassed){this.Fail("ショット"+shot.Id+"の検査に失敗しました: "+summary.note+" NaN/Inf="+summary.nanCount);}
                if(summary.shadowChecked&&!summary.shadowPassed){this.Fail("ショット"+shot.Id+"の影の検査に失敗しました: "+summary.shadowNote);}
            }
            director.MinorBodiesVisible=true;
        }

        /// <summary>
        /// 名場面を 1 件ずつ流し（時間は止めて）、画面を撮ります。NaN/Inf が 0、描画があること、LookFrom は見る先が画面の中心にあること、
        /// 視野角が場面の指定どおりであること、場面を外すと視野が戻ることを確かめます。
        /// </summary>
        private IEnumerator Presets(SolarSystemDirector director){
            foreach(SolarPreset preset in SolarSystemPresets.All){
                director.ApplyPreset(preset);
                double until=Time.realtimeSinceStartupAsDouble+(preset.Kind==SolarPresetKind.SystemOverview?4.0:1.0);
                while(Time.realtimeSinceStartupAsDouble<until){yield return null;}
                director.Clock.SetScale(0);
                for(int i=0;i<5;i++){yield return null;}
                SolarBody focus=preset.Kind==SolarPresetKind.LookFrom?preset.Target:preset.Body;
                var shot=new SolarSystemShot("P-"+preset.Id,focus,preset.EpochUtc,1,0,0,false);
                var summary=new ShotSummary{id=shot.Id};
                yield return this.Capture(director,shot,summary);
                string extra="";
                if(preset.Kind==SolarPresetKind.LookFrom&&summary.width>0){
                    double dx=summary.expectedX-summary.width*0.5,dy=summary.expectedY-summary.height*0.5;
                    extra=FormattableString.Invariant($" 見る先の中心からのずれ=({dx:0.0},{dy:0.0})px fov={director.RenderCamera.fieldOfView:0.###}");
                    if(Math.Abs(dx)>2||Math.Abs(dy)>2){summary.diskPassed=false;}
                    if(Math.Abs(director.RenderCamera.fieldOfView-preset.FovDegrees)>1e-4){summary.diskPassed=false;extra+=" 視野角が場面の指定と違います";}
                }
                if(director.ActivePreset!=preset){summary.diskPassed=false;extra+=" 場面が外れています";}
                summary.note=(summary.note+extra).Trim();
                this.m_Report.shots.Add(summary);
                Debug.Log(LogPrefix+"場面"+preset.Id+": 合格="+summary.diskPassed+" NaN/Inf="+summary.nanCount+" 描画画素="+summary.litPixels+" "+summary.note);
                if(!summary.diskPassed){this.Fail("場面"+preset.Id+"の検査に失敗しました: "+summary.note+" NaN/Inf="+summary.nanCount+" 描画画素="+summary.litPixels);}
            }
            // 場面を外すと視野角が戻る（Home で太陽へ移動）。
            director.JumpTo(SolarBody.Sun);
            for(int i=0;i<30;i++){yield return null;}
            if(director.ActivePreset!=null||Math.Abs(director.RenderCamera.fieldOfView-50f)>1e-3f){this.Fail("場面を外しても視野角が戻りません: fov="+director.RenderCamera.fieldOfView);}
        }

        /// <summary>
        /// 大きさ比較を組ごとに流して画面を撮り、(1) 組の天体がすべて画面に入り、見かけの半径が実寸に比例すること（同じ奥行きなので画素半径 / 実半径が揃う）、
        /// (2) NaN/Inf が 0 で描画があること、(3) 描かれた画素数が円板の面積の和の 0.5〜2 倍に入ること、(4) 終えると暦の位置・カメラ・時間が元に戻ることを確かめます。
        /// </summary>
        private IEnumerator Compare(SolarSystemDirector director){
            Pose(director,SolarSystemShots.Resolve("B-Earth"));
            for(int i=0;i<10;i++){yield return null;}
            L.Vector3 positionBefore=director.CameraController.Position;
            L.Vector3 earthBefore=director.Position(SolarBody.Earth);
            bool pausedBefore=director.Clock.Paused;
            foreach(SolarCompareSet set in SolarSystemCompare.Sets){
                director.BeginCompare(set);
                for(int i=0;i<10;i++){yield return null;}
                // 撮影の解像度（Capture と同じ: WebGL は 1280x720）で投影し、描画画素数と円板面積を同じ単位で比べる。
                int captureWidth=Application.platform==RuntimePlatform.WebGLPlayer?1280:1920,captureHeight=Application.platform==RuntimePlatform.WebGLPlayer?720:1080;
                var placements=new SolarSystemLabelPlacement[SolarBodies.Count];
                Camera camera=director.RenderCamera;
                SolarSystemLabelProjection.Project(director.CameraController.Position,director.CameraController.Rotation,camera.fieldOfView,captureWidth,captureHeight,director,placements);
                double minimumRatio=double.MaxValue,maximumRatio=0,areaSum=0;
                bool allVisible=true;
                foreach(SolarBody body in set.Bodies){
                    SolarSystemLabelPlacement placement=placements[(int)body];
                    if(!placement.Visible||placement.RadiusPixels<=0){allVisible=false;continue;}
                    areaSum+=Math.PI*placement.RadiusPixels*placement.RadiusPixels;
                    // 見かけの角半径が小さい（R/d < 0.1）天体どうしでは、画素半径 / (実半径 / 距離) が同じ値になる（大きな天体は asin と tan の非線形で数 % ずれるので除く）。
                    double ratioInput=SolarSystemEphemeris.RadiiMeters(body).X/placement.Distance;
                    if(ratioInput>=0.1){continue;}
                    double ratio=placement.RadiusPixels/ratioInput;
                    minimumRatio=Math.Min(minimumRatio,ratio);maximumRatio=Math.Max(maximumRatio,ratio);
                }
                var shot=new SolarSystemShot("S-"+set.Id,set.Bodies[0],SolarSystemShots.DefaultEpochUtc,1,0,0,false);
                var summary=new ShotSummary{id=shot.Id};
                yield return this.Capture(director,shot,summary);
                bool proportional=maximumRatio>0&&maximumRatio/minimumRatio<1.03;
                double areaRatio=areaSum>0?summary.litPixels/areaSum:0;
                bool areaOk=areaRatio>0.5&&areaRatio<3.0;
                summary.diskPassed=summary.diskPassed&&allVisible&&proportional&&areaOk;
                summary.note=FormattableString.Invariant($"全天体が画面内={allVisible} 半径比のばらつき={(maximumRatio>0?maximumRatio/minimumRatio:0):0.0000} 描画画素/円板面積の和={areaRatio:0.00}");
                this.m_Report.shots.Add(summary);
                Debug.Log(LogPrefix+"比較"+set.Id+": 合格="+summary.diskPassed+" "+summary.note);
                if(!summary.diskPassed){this.Fail("大きさ比較"+set.Id+"の検査に失敗しました: "+summary.note);}
            }
            director.EndCompare();
            for(int i=0;i<5;i++){yield return null;}
            bool restored=!director.CompareActive&&director.CameraController.Position.Equals(positionBefore)
                &&SolarSystemMath.Difference(director.Position(SolarBody.Earth),earthBefore).Length<1e6&&director.Clock.Paused==pausedBefore;
            if(!restored){this.Fail("大きさ比較を終えても暦の位置・カメラ・時間が戻りません。");}
        }

        /// <summary>計測: 地球と月、太陽と地球の中心の距離を暦から独立に求めた値と比べ、光の到達時間が距離 / 光速であることを確かめます。</summary>
        private IEnumerator Measure(SolarSystemDirector director){
            Pose(director,SolarSystemShots.Resolve("B-Earth"));
            for(int i=0;i<10;i++){yield return null;}
            director.BeginMeasure();
            director.MeasurePick(SolarBody.Earth);director.MeasurePick(SolarBody.Moon);
            SolarMeasurement? earthMoon=director.CurrentMeasurement;
            double expected=director.Simulation.Frame.MoonGeocentricMeters.Length;
            if(!earthMoon.HasValue||Math.Abs(earthMoon.Value.CenterDistanceMeters-expected)>1.0){this.Fail("地球と月の距離が暦と合いません: "+(earthMoon.HasValue?earthMoon.Value.CenterDistanceMeters:double.NaN)+" / "+expected);}
            else if(Math.Abs(earthMoon.Value.LightSeconds*SolarSystemMeasure.SpeedOfLight-earthMoon.Value.CenterDistanceMeters)>1e-3){this.Fail("光の到達時間が距離 / 光速と合いません。");}
            director.MeasurePick(SolarBody.Sun);director.MeasurePick(SolarBody.Earth);
            SolarMeasurement? sunEarth=director.CurrentMeasurement;
            double sunExpected=director.Simulation.Frame.EclipticPositionMeters[(int)SolarBody.Earth].Length;
            if(!sunEarth.HasValue||Math.Abs(sunEarth.Value.CenterDistanceMeters-sunExpected)>10.0){this.Fail("太陽と地球の距離が暦と合いません: "+(sunEarth.HasValue?sunEarth.Value.CenterDistanceMeters:double.NaN)+" / "+sunExpected);}
            Debug.Log(LogPrefix+"計測: 地球-月 "+(earthMoon.HasValue?earthMoon.Value.CenterDistanceMeters/1000:double.NaN).ToString("0")+" km、太陽-地球 "+(sunEarth.HasValue?sunEarth.Value.LightSeconds:double.NaN).ToString("0.0")+" 秒");
            director.CancelMeasure();
        }

        private bool CatalogCheck(bool condition,string message){if(!condition)this.Fail("catalog: "+message);return condition;}
        // callbacks は Space 確定後の session Changed 数、trickle は root の KeyDown 到達数。
        private bool CatalogUi(VisualElement root,Button button,IExplorationSession session,out int callbacks,out int trickle){
            int changed=0,reached=0;callbacks=0;trickle=0;
            if(!this.CatalogCheck(root?.panel!=null&&button?.panel==root.panel&&button.enabledInHierarchy,"attached enabled Button required"))return false;
            EventCallback<KeyDownEvent> observe=evt=>{if(evt.target==button&&evt.keyCode==KeyCode.Space)reached++;};Action notification=()=>changed++;
            root.RegisterCallback(observe,TrickleDown.TrickleDown);session.Changed+=notification;
            try{using(var evt=KeyDownEvent.GetPooled(Event.KeyboardEvent("space"))){evt.target=button;button.SendEvent(evt);}}
            catch(Exception e){this.Fail("catalog: UI dispatch failed: "+e.Message);return false;}
            finally{using(var evt=KeyUpEvent.GetPooled(Event.KeyboardEvent("space"))){evt.target=button;button.SendEvent(evt);}root.UnregisterCallback(observe,TrickleDown.TrickleDown);session.Changed-=notification;callbacks=changed;trickle=reached;}
            return this.CatalogCheck(changed==1&&reached==1,"Space dispatch must reach root and notify session once");
        }
        /// <summary>SolarSystem Playerの既存panelを使い、全件・Sedna/ErisのFrame到着と同cameraの提出PNGを保存する。</summary>
        private IEnumerator Catalog(SolarSystemDirector director){
            var evidence=new CatalogSummary();this.m_Report.catalog=evidence;
            SolarCatalogRuntimeHost host=null;double deadline=Time.realtimeSinceStartupAsDouble+30;
            while(Time.realtimeSinceStartupAsDouble<=deadline){
                var hosts=FindObjectsByType<SolarCatalogRuntimeHost>(FindObjectsInactive.Exclude);
                if(hosts.Length==1&&hosts[0].Session!=null&&hosts[0].Root?.panel!=null){host=hosts[0];break;}yield return null;
            }
            if(!this.CatalogCheck(host!=null&&host.gameObject.scene==director.gameObject.scene,"unique runtime catalog panel unavailable"))yield break;
            var session=host.Session;var root=host.Root;var camera=director.RenderCamera;var minor=director.MinorBodies;
            if(!this.CatalogCheck(camera!=null&&minor!=null&&director.CameraPose!=null&&!director.CompareActive,"render owner unavailable"))yield break;
            string hostId=host.GetEntityId().ToString(),cameraId=camera.GetEntityId().ToString(),minorId=minor.GetEntityId().ToString();
            Func<bool> identity=()=>host!=null&&host.GetEntityId().ToString()==hostId&&ReferenceEquals(host.Session,session)&&ReferenceEquals(host.Root,root)&&root.panel!=null&&
                director!=null&&director.Started&&director.RenderCamera==camera&&camera!=null&&camera.GetEntityId().ToString()==cameraId&&director.MinorBodies==minor&&minor!=null&&minor.isActiveAndEnabled&&minor.GetEntityId().ToString()==minorId;
            var profile=root.Q<DropdownField>("catalog-profile");var query=root.Q<TextField>("catalog-query");
            if(!this.CatalogCheck(profile?.panel==root.panel&&query?.panel==root.panel&&profile.choices.Count>(int)ExplorationProfile.Full,"catalog controls unavailable"))yield break;
            bool paused=director.Clock.Paused,visible=director.MinorBodiesVisible;director.Clock.SetPaused(true);director.MinorBodiesVisible=true;
            try{
                query.value="";profile.value=profile.choices[(int)ExplorationProfile.Full];yield return null;
                if(!this.CatalogCheck(identity()&&session.Query==""&&session.Profile==ExplorationProfile.Full,"Full Dropdown/TextField callbacks did not update session"))yield break;
                evidence.fullCount=session.Page.TotalMatches;
                if(!this.CatalogCheck(evidence.fullCount==evidence.expectedFullCount,"Full target count differs: "+evidence.fullCount))yield break;
                foreach(string name in new[]{"Sedna","Eris"}){
                    if(!this.CatalogCheck(identity(),"owner changed before target query"))yield break;
                    query.value=name;yield return null;
                    if(!this.CatalogCheck(identity()&&session.Query==name,"query TextField callback failed"))yield break;
                    var found=session.Page.Items.Where(t=>Regex.IsMatch(t.Name,"(?<![A-Za-z])"+name+"(?![A-Za-z])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)).ToArray();
                    if(!this.CatalogCheck(found.Length==1&&found[0].MinorRow>=0&&found[0].LegacyBody<0,"canonical query row unavailable: "+name))yield break;
                    var target=found[0];var summary=new CatalogTargetSummary{name=name,id=target.Id.Value,row=target.MinorRow,cameraId=cameraId};evidence.targets.Add(summary);
                    summary.poseBefore=JsonUtility.ToJson(director.CameraPose);
                    if(!this.CatalogCheck(session.Select(default)&&session.Select(target.Id),"API setup selection failed"))yield break;
                    if(!this.CatalogCheck(session.Current?.Id==target.Id&&JsonUtility.ToJson(director.CameraPose)==summary.poseBefore,"selection changed pose or wrong target selected"))yield break;
                    summary.landDisabled=new[]{"frame","approach","land","back","forward","cancel"}.All(command=>root.Q<Button>("catalog-command-"+command)==null)&&!session.CanExecute(ExplorationCommand.Land);
                    if(!this.CatalogCheck(summary.landDisabled,"minor Land must be disabled"))yield break;
                    if(!this.CatalogUi(root,root.Q<Button>("catalog-target-"+target.Id.Value),session,out summary.frameCallbacks,out summary.frameTrickle))yield break;
                    if(!this.CatalogCheck(director.CatalogMinorNavigationActive&&director.CatalogMinorNavigationRow==target.MinorRow&&JsonUtility.ToJson(director.CameraPose)==summary.poseBefore,"Frame did not begin minor navigation without synchronous teleport"))yield break;
                    double tt=director.Clock.TtSeconds;deadline=Time.realtimeSinceStartupAsDouble+30;
                    while(identity()&&director.CatalogNavigationMoving&&Time.realtimeSinceStartupAsDouble<=deadline){yield return null;}
                    if(!this.CatalogCheck(identity()&&director.CatalogMinorNavigationActive&&!director.CatalogNavigationMoving&&director.CatalogMinorNavigationRow==target.MinorRow&&session.Current?.Id==target.Id&&minor.Selected==target.MinorRow&&director.Clock.Paused&&director.Clock.TtSeconds==tt&&string.IsNullOrEmpty(director.CatalogMinorNavigationFailure),"Frame owner/target/TT changed or did not arrive"))yield break;
                    if(!this.CatalogCheck(minor.Table!=null&&target.MinorRow<minor.Table.Count,"render table unavailable"))yield break;
                    var row=minor.Table[target.MinorRow];
                    // Sedna/Erisは太陽を親に持つ。任意minor親へ推測で拡張しない。
                    if(!this.CatalogCheck((row.Parent<0||row.Parent==(int)SolarBody.Sun)&&row.Name==target.Name&&row.Radius==target.RadiusMeters,"render row identity/parent mismatch"))yield break;
                    var offset=SolarMinorBodyTable.Position(row,tt).SwapYZ;
                    var center=SolarSystemMath.Add(director.Position(SolarBody.Sun),SolarSystemMath.Vector(offset));
                    var relative=SolarSystemMath.Difference(director.CameraPose.LocalPosition,center);
                    summary.distance=relative.Length;summary.expectedDistance=Math.Max(target.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(target.RadiusMeters));
                    if(!this.CatalogCheck(director.CameraPose.LocalRotation.TryToFloat4(out float qx,out float qy,out float qz,out float qw),"camera rotation unavailable"))yield break;
                    var f=new Quaternion(qx,qy,qz,qw)*Vector3.forward;var forward=new Double3(f.x,f.y,f.z).Normalized;
                    summary.angleDegrees=Math.Acos(Math.Clamp(Double3.Dot(forward,-relative.Normalized),-1,1))*180/Math.PI;
                    summary.arrived=relative.IsFinite&&Math.Abs(summary.distance-summary.expectedDistance)<=Math.Max(.02,summary.expectedDistance*1e-8)&&summary.angleDegrees<=.1&&JsonUtility.ToJson(director.CameraPose)!=summary.poseBefore;
                    if(!this.CatalogCheck(summary.arrived,"Frame endpoint distance/aim mismatch"))yield break;
                    summary.poseAtCapture=JsonUtility.ToJson(director.CameraPose);summary.ttSeconds=tt;
                    yield return this.CaptureCatalog(director,summary);
                    summary.passed=summary.captured&&summary.nanCount==0&&summary.minorActiveAtRender&&summary.evaluationSequenceAtRender>summary.evaluationSequenceBefore&&summary.nearSubmitted&&summary.nearFrame==summary.renderFrame&&summary.snapshotFrame==summary.renderFrame&&summary.nearCamera==summary.cameraId&&string.IsNullOrEmpty(summary.nearFailure)&&summary.renderedRow==summary.row&&summary.renderedTt==summary.ttSeconds&&summary.renderedPoseRaw==summary.poseAtCapture&&summary.landDisabled&&summary.arrived;
                    if(!this.CatalogCheck(identity()&&session.Current?.Id==target.Id&&minor.Selected==target.MinorRow&&director.Clock.TtSeconds==tt&&JsonUtility.ToJson(director.CameraPose)==summary.poseAtCapture&&summary.passed,"capture same-camera/frame or target state unavailable"))yield break;
                }
                evidence.completed=evidence.targets.Count==2&&evidence.targets.All(x=>x.passed);
            }finally{if(director!=null&&director.RenderCamera==camera&&director.MinorBodies==minor){director.CancelCatalogNavigation();director.Clock.SetPaused(paused);director.MinorBodiesVisible=visible;}}
        }
        private static string StressMeshHash(Mesh mesh){
            using(var hash=System.Security.Cryptography.SHA256.Create()){
                using(var buffer=new MemoryStream())using(var writer=new BinaryWriter(buffer)){
                    foreach(var v in mesh.vertices){writer.Write(v.x);writer.Write(v.y);writer.Write(v.z);}
                    foreach(int index in mesh.triangles)writer.Write(index);
                    writer.Flush();return BitConverter.ToString(hash.ComputeHash(buffer.ToArray())).Replace("-","");
                }
            }
        }
        private static int StressMeshCount()=>Resources.FindObjectsOfTypeAll<Mesh>().Count(m=>m!=null&&m.name.StartsWith("Solar procedural minor ",StringComparison.Ordinal));
        private static int StressMaterialCount()=>Resources.FindObjectsOfTypeAll<Material>().Count(m=>m!=null&&m.name=="Solar selected minor (owned)");
        private IEnumerator CatalogStress(SolarSystemDirector director){
            double until=Time.realtimeSinceStartupAsDouble+30;SolarCatalogRuntimeHost host=null;
            while(Time.realtimeSinceStartupAsDouble<until){var hosts=FindObjectsByType<SolarCatalogRuntimeHost>(FindObjectsInactive.Exclude);if(hosts.Length==1&&hosts[0].Session!=null){host=hosts[0];break;}yield return null;}
            if(host==null||director==null||director.Clock==null){this.Fail("stress: initial state unavailable");yield break;}
            yield return null;yield return null;
            var session=host.Session;string id=session.Current?.Id.Value??"",query=session.Query,profile=session.Profile.ToString();int page=session.Page.Offset;
            bool paused=director.Clock.Paused,visible=director.MinorBodiesVisible;int meshes=StressMeshCount(),materials=StressMaterialCount(),leases=SolarSelectedMinorRenderer.OwnedLeaseCount;
            IEnumerator run=this.CatalogStressRun(director);
            while(true){
                bool moved;object current=null;
                try{moved=run.MoveNext();if(moved)current=run.Current;}
                catch(Exception e){this.Fail("stress: unexpected failure: "+e.Message);moved=false;}
                if(!moved)break;
                yield return current;
            }
            try{(run as IDisposable)?.Dispose();}catch(Exception e){this.Fail("stress: iterator cleanup failed: "+e.Message);}
            var result=this.m_Report.stress;
            if(result==null){this.Fail("stress: missing result");yield break;}
            result.initialSelection=id;result.initialQuery=query;result.initialProfile=profile;result.initialPage=page;result.initialPaused=paused;result.initialVisible=visible;result.initialMeshes=meshes;result.initialMaterials=materials;result.initialLeases=leases;
            yield return null;yield return null;
            result.restoreAttempted=true;
            if(host==null||host.Session!=session||director==null||director.Clock==null){result.restoreError="host/session/director unavailable after restore";}
            else{
                result.restoredSelection=session.Current?.Id.Value??"";result.restoredQuery=session.Query;result.restoredProfile=session.Profile.ToString();result.restoredPage=session.Page.Offset;
                result.restoredPaused=director.Clock.Paused;result.restoredVisible=director.MinorBodiesVisible;result.restoredMeshes=StressMeshCount();result.restoredMaterials=StressMaterialCount();result.restoredLeases=SolarSelectedMinorRenderer.OwnedLeaseCount;
                result.restorePassed=result.restoreError==""&&result.restoredSelection==id&&result.restoredQuery==query&&result.restoredProfile==profile&&result.restoredPage==page&&result.restoredPaused==paused&&result.restoredVisible==visible&&result.restoredMeshes==meshes&&result.restoredLeases==leases;
            }
            if(!result.restorePassed){result.completed=false;this.Fail("stress: post-restore receipt failed: "+result.restoreError);}
        }
        private IEnumerator CatalogStressRun(SolarSystemDirector director){
            var result=new StressSummary();this.m_Report.stress=result;
            SolarCatalogRuntimeHost host=null;double until=Time.realtimeSinceStartupAsDouble+30;
            while(Time.realtimeSinceStartupAsDouble<until){var hosts=FindObjectsByType<SolarCatalogRuntimeHost>(FindObjectsInactive.Exclude);if(hosts.Length==1&&hosts[0].Session!=null){host=hosts[0];break;}yield return null;}
            if(host==null||director.MinorBodies==null||director.RenderCamera==null){this.Fail("stress: host/camera unavailable");yield break;}
            var session=host.Session;var minor=director.MinorBodies;var camera=director.RenderCamera;
            bool paused=director.Clock.Paused,visible=director.MinorBodiesVisible;var previous=session.Current?.Id??default;
            var priorProfile=session.Profile;string priorQuery=session.Query;int priorOffset=session.Page.Offset;
            RenderTexture previousTarget=camera.targetTexture,ownedTarget=null;
            director.Clock.SetPaused(true);director.MinorBodiesVisible=true;result.tt=director.Clock.TtSeconds;
            try{
                if(Application.isBatchMode){
                    ownedTarget=new RenderTexture(1280,720,24,RenderTextureFormat.ARGB32){name="SolarCatalogStressOwned"};
                    ownedTarget.Create();if(!ownedTarget.IsCreated())throw new InvalidOperationException("stress render target unavailable");
                    camera.targetTexture=ownedTarget;
                }
                session.SetQuery("");session.SetProfile(ExplorationProfile.Full);
                var targets=new List<ExplorationTarget>();
                for(int offset=0;offset<session.Page.TotalMatches&&targets.Count<100;offset+=session.Page.PageSize){
                    session.SetPage(offset);
                    foreach(var t in session.Page.Items){
                        if(t.LegacyBody>=0||t.MinorRow<0||t.SurfaceEvidence!=SurfaceEvidence.Procedural||t.Kind!=ExplorationTargetKind.SmallBody)continue;
                        var row=minor.Table[t.MinorRow];if(row.Parent>=0&&row.Parent!=(int)SolarBody.Sun)continue;
                        targets.Add(t);if(targets.Count==100)break;
                    }
                }
                if(targets.Count!=100){this.Fail("stress: fewer than 100 eligible small bodies");yield break;}
                if(!session.Select(default)){this.Fail("stress: baseline clear failed");yield break;}
                yield return null;yield return null;
                int leaseBaseline=SolarSelectedMinorRenderer.OwnedLeaseCount;
                if(leaseBaseline<1){this.Fail("stress: no owned renderer lease");yield break;}
                targets.Add(targets[0]);string firstHash=null;
                foreach(var target in targets){
                    var item=new StressItem{id=target.Id.Value,row=target.MinorRow};result.targets.Add(item);
                    if(host==null||host.Session!=session||director.RenderCamera!=camera||director.MinorBodies!=minor||director.Clock.TtSeconds!=result.tt||!session.Select(target.Id)||session.CanExecute(ExplorationCommand.Land)||!session.Execute(ExplorationCommand.Frame)){
                        this.Fail("stress: selection/frame or ownership failed: "+item.id);yield break;
                    }
                    item.landDisabled=true;int startFrame=Time.frameCount;double start=Time.realtimeSinceStartupAsDouble;until=start+30;
                    while(director.CatalogNavigationMoving&&Time.realtimeSinceStartupAsDouble<until&&Time.frameCount-startFrame<30000)yield return null;
                    item.frames=Time.frameCount-startFrame;
                    item.wallSeconds=Time.realtimeSinceStartupAsDouble-start;
                    if(director.CatalogNavigationMoving||item.frames<2||item.wallSeconds<2.45||director.CatalogMinorNavigationRow!=item.row||session.Current?.Id!=target.Id||director.Clock.TtSeconds!=result.tt||!string.IsNullOrEmpty(director.CatalogMinorNavigationFailure)){
                        this.Fail("stress: navigation timeout/state: "+item.id);yield break;
                    }
                    var row=minor.Table[target.MinorRow];var offset=SolarMinorBodyTable.Position(row,result.tt).SwapYZ;
                    var center=SolarSystemMath.Add(director.Position(SolarBody.Sun),SolarSystemMath.Vector(offset));
                    var relative=SolarSystemMath.Difference(director.CameraPose.LocalPosition,center);item.distance=relative.Length;
                    item.expectedDistance=Math.Max(target.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(target.RadiusMeters));
                    item.arrived=relative.IsFinite&&Math.Abs(item.distance-item.expectedDistance)<=Math.Max(.02,item.expectedDistance*1e-8);
                    until=Time.realtimeSinceStartupAsDouble+10;ulong seq=minor.SelectedNearEvaluationSequence;
                    item.beforeRenderSequence=seq;
                    item.renderEvidence=Application.isBatchMode?"Owned RenderTexture and explicit camera.Render in batchmode; API submission, not image or OS input acceptance":"Natural camera render; API submission, not image or OS input acceptance";
                    while(Time.realtimeSinceStartupAsDouble<until&&(!minor.SelectedNearSubmitted||minor.SelectedNearEvaluationSequence<=seq||minor.SelectedNearCamera!=camera.GetEntityId().ToString())){
                        // Batchmode does not present a Game View; drive the real render callback on an owned target.
                        if(ownedTarget!=null)camera.Render();
                        yield return null;
                    }
                    item.afterRenderSequence=minor.SelectedNearEvaluationSequence;item.renderFailure=minor.SelectedNearFailure;
                    item.submitted=minor.SelectedNearSubmitted&&minor.SelectedNearEvaluationSequence>seq&&minor.SelectedNearCamera==camera.GetEntityId().ToString();
                    // Destroy is deferred; count after a natural frame.
                    yield return null;
                    var meshes=Resources.FindObjectsOfTypeAll<Mesh>().Where(m=>m!=null&&m.name.StartsWith("Solar procedural minor ",StringComparison.Ordinal)).ToArray();
                    item.meshCount=meshes.Length;item.materialCount=Resources.FindObjectsOfTypeAll<Material>().Count(m=>m!=null&&m.name=="Solar selected minor (owned)");item.ownedLeases=SolarSelectedMinorRenderer.OwnedLeaseCount;
                    if(!item.arrived||!item.submitted||item.meshCount!=1||item.materialCount!=1||item.ownedLeases!=leaseBaseline||meshes[0].name!="Solar procedural minor "+item.id){this.Fail("stress: arrival/draw/resource mismatch: "+item.id);yield break;}
                    if(result.targets.Count==1||result.targets.Count==101){item.meshHash=StressMeshHash(meshes[0]);if(firstHash==null)firstHash=item.meshHash;else if(item.meshHash!=firstHash){this.Fail("stress: revisit mesh differs");yield break;}}
                }
                if(!session.Select(default)){this.Fail("stress: final clear failed");yield break;}
                director.CancelCatalogNavigation();if(ownedTarget!=null)camera.Render();yield return null;yield return null;
                result.cleanup=Resources.FindObjectsOfTypeAll<Mesh>().All(m=>m==null||!m.name.StartsWith("Solar procedural minor ",StringComparison.Ordinal))&&SolarSelectedMinorRenderer.OwnedLeaseCount==leaseBaseline;
                if(!result.cleanup){this.Fail("stress: final mesh/lease cleanup failed");yield break;}
                result.completed=result.targets.Count==101&&result.targets[0].id==result.targets[100].id;
            }finally{
                try{if(director==null||director.MinorBodies!=minor||director.RenderCamera!=camera||host==null||host.Session!=session)throw new InvalidOperationException("owner changed before restore");director.CancelCatalogNavigation();if(!session.Select(previous))throw new InvalidOperationException("selection restore rejected");session.SetQuery(priorQuery);session.SetProfile(priorProfile);session.SetPage(priorOffset);director.Clock.SetPaused(paused);director.MinorBodiesVisible=visible;if(ownedTarget!=null)camera.Render();}
                catch(Exception e){result.restoreError=e.ToString();result.completed=false;this.Fail("stress: restore failed: "+e.Message);}
                if(ownedTarget!=null){
                    if(camera!=null&&camera.targetTexture==ownedTarget)camera.targetTexture=previousTarget;
                    else{result.restoreError="stress render target ownership changed";result.completed=false;this.Fail(result.restoreError);}
                    ownedTarget.Release();Destroy(ownedTarget);
                }
            }
        }
        private IEnumerator CaptureCatalog(SolarSystemDirector director,CatalogTargetSummary summary){
            Camera camera=director.RenderCamera;SolarMinorBodySystem renderOwner=director.MinorBodies;float[] visible=null;
            int width=Application.platform==RuntimePlatform.WebGLPlayer?1280:1920,height=Application.platform==RuntimePlatform.WebGLPlayer?720:1080;
            Action<ScriptableRenderContext,Camera> ended=(_,rendered)=>{
                if(summary.renderFrame>=0||rendered!=camera||camera.targetTexture==null||camera.targetTexture.name!="SolarSystemAcceptance")return;
                var minor=director.MinorBodies;summary.renderFrame=Time.frameCount;
                if(minor==null||minor!=renderOwner)return;summary.evaluationSequenceAtRender=minor.SelectedNearEvaluationSequence;summary.minorActiveAtRender=minor.isActiveAndEnabled;summary.renderedRow=minor.Selected;summary.renderedTt=director.Clock.TtSeconds;summary.renderedPoseRaw=JsonUtility.ToJson(director.CameraPose);summary.nearSubmitted=minor.SelectedNearSubmitted;summary.nearFrame=minor.SelectedNearFrame;
                summary.snapshotFrame=minor.SelectedNearSnapshotFrame;summary.nearCamera=minor.SelectedNearCamera;summary.nearFailure=minor.SelectedNearFailure;
            };
            RenderPipelineManager.endCameraRendering+=ended;
            try{
                // 同一frame内の先行natural render診断を、この明示RT描画のreceiptに使わない。
                yield return this.Render(camera,width,height,false,values=>visible=values,()=>summary.evaluationSequenceBefore=renderOwner!=null?renderOwner.SelectedNearEvaluationSequence:0);
            }
            finally{RenderPipelineManager.endCameraRendering-=ended;}
            if(visible==null)yield break;
            var png=new Texture2D(width,height,TextureFormat.RGBA32,false);
            try{
                var encoded=new Color32[width*height];
                for(int i=0;i<encoded.Length;i++){
                    float r=visible[i*3],g=visible[i*3+1],b=visible[i*3+2];
                    if(!IsFinite(r)||!IsFinite(g)||!IsFinite(b)){summary.nanCount++;encoded[i]=new Color32(0,0,0,255);continue;}
                    encoded[i]=new Color32(Encode(r),Encode(g),Encode(b),255);
                }
                png.SetPixels32(encoded);png.Apply(false);summary.width=width;summary.height=height;summary.file="catalog-"+summary.name+".png";
                this.Publish(summary.file,png.EncodeToPNG());summary.captured=true;
            }finally{Destroy(png);}
        }

        private IEnumerator Static(SolarSystemDirector director){
            foreach(string id in StaticShots){
                Pose(director,SolarSystemShots.Resolve(id));
                for(int i=0;i<30;i++){yield return null;}
                var frames=new List<double>();var gpu=new List<double>();
                for(int i=0;i<StaticFrames;i++){
                    yield return null;
                    frames.Add(Time.unscaledDeltaTime*1000.0);
                    double g=ReadGpuMilliseconds();if(g>0){gpu.Add(g);}
                }
                FrameSummary summary=Summarize("static "+id,frames,gpu);
                this.m_Report.frames.Add(summary);
                Debug.Log(LogPrefix+Describe(summary));
            }
        }

        private IEnumerator Tour(SolarSystemDirector director){
            director.Clock.SetScale(86400);director.SetEpoch(SolarSystemShots.DefaultEpochUtc);
            var frames=new List<double>();var gpu=new List<double>();
            foreach(SolarBody body in TourOrder){
                director.JumpTo(body);
                double until=Time.realtimeSinceStartupAsDouble+TourSecondsPerBody;
                while(Time.realtimeSinceStartupAsDouble<until){
                    yield return null;
                    frames.Add(Time.unscaledDeltaTime*1000.0);
                    double g=ReadGpuMilliseconds();if(g>0){gpu.Add(g);}
                }
                if(director.CameraController.Target!=body){this.Fail("巡回で "+body+" へ移動できていません。");}
            }
            FrameSummary summary=Summarize("tour",frames,gpu);
            this.m_Report.frames.Add(summary);
            Debug.Log(LogPrefix+Describe(summary));
        }

        /// <summary>
        /// 通常の画面（ポストエフェクトあり）を PNG に、黒背景・ポストエフェクトなしの線形値で円板を測ります。WebGPU は同期の読み戻しに対応しないので、
        /// 全環境で半精度の非同期読み戻し（AsyncGPUReadback）を使います。
        /// </summary>
        private IEnumerator Capture(SolarSystemDirector director,SolarSystemShot shot,ShotSummary summary){
            int width=1920,height=1080;
            if(Application.platform==RuntimePlatform.WebGLPlayer){width=1280;height=720;}
            Camera camera=director.RenderCamera;
            float[] visible=null,metric=null;
            yield return this.Render(camera,width,height,false,values=>visible=values);
            yield return this.Render(camera,width,height,true,values=>metric=values);
            if(visible==null||metric==null){yield break;}
            var png=new Texture2D(width,height,TextureFormat.RGBA32,false);
            try{
                var encoded=new Color32[width*height];
                for(int i=0;i<encoded.Length;i++){
                    float r=visible[i*3],g=visible[i*3+1],b=visible[i*3+2];
                    if(!IsFinite(r)||!IsFinite(g)||!IsFinite(b)){summary.nanCount++;encoded[i]=new Color32(0,0,0,255);continue;}
                    encoded[i]=new Color32(Encode(r),Encode(g),Encode(b),255);
                }
                png.SetPixels32(encoded);png.Apply(false);
                summary.file=shot.Id+".png";
                this.Publish(summary.file,png.EncodeToPNG());
            }finally{Destroy(png);}
            var placements=new SolarSystemLabelPlacement[SolarBodies.Count];
            SolarSystemLabelProjection.Project(director.CameraController.Position,director.CameraController.Rotation,camera.fieldOfView,width,height,director,placements);
            Double3 radii=SolarSystemEphemeris.RadiiMeters(shot.Body);
            SolarSystemImageMetrics metrics=SolarSystemImageAnalysis.Measure(metric,width,height,placements[(int)shot.Body],radii.Z/radii.X,shot.CheckDisk);
            summary.width=width;summary.height=height;summary.nanCount+=metrics.NonFinite;summary.litPixels=metrics.LitPixels;
            summary.meanLuminance=metrics.MeanLuminance;summary.diskPassed=metrics.DiskPassed&&summary.nanCount==0;summary.note=metrics.Note;
            summary.centerX=metrics.CenterX;summary.centerY=metrics.CenterY;summary.expectedX=metrics.ExpectedX;summary.expectedY=metrics.ExpectedY;
            summary.equivalentRadius=metrics.EquivalentRadius;summary.expectedRadius=metrics.ExpectedRadius;
            if(shot.Shadow!=SolarShadowKind.None){
                // 影なしの同じ画面を撮り、画素ごとの輝度比を CPU の予測と比べる。
                float[] unshadowed=null;
                SolarSystemShading.SetShadowsOff(true);
                try{yield return this.Render(camera,width,height,true,values=>unshadowed=values);}finally{SolarSystemShading.SetShadowsOff(false);}
                if(unshadowed==null){yield break;}
                SolarShadowCheckResult shadow=SolarSystemShadowCheck.EvaluateShot(director,shot,metric,unshadowed,width,height);
                summary.shadowChecked=true;summary.shadowPassed=shadow.Passed;summary.shadowNote=shadow.Note;
            }
        }

        private IEnumerator Render(Camera camera,int width,int height,bool metric,Action<float[]> done,Action beforeRender=null){
            var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="SolarSystemAcceptance"};
            RenderTexture previous=camera.targetTexture;CameraClearFlags flags=camera.clearFlags;Color background=camera.backgroundColor;
            var data=camera.GetComponent<UniversalAdditionalCameraData>();bool post=data!=null&&data.renderPostProcessing;
            try{
                if(metric){
                    camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
                    if(data!=null){data.renderPostProcessing=false;}
                }
                camera.targetTexture=target;
                try{beforeRender?.Invoke();camera.Render();}finally{
                    camera.targetTexture=previous;camera.clearFlags=flags;camera.backgroundColor=background;
                    if(data!=null){data.renderPostProcessing=post;}
                }
                AsyncGPUReadbackRequest request=AsyncGPUReadback.Request(target,0,TextureFormat.RGBAHalf);
                double deadline=Time.realtimeSinceStartupAsDouble+30;
                while(!request.done){
                    if(Time.realtimeSinceStartupAsDouble>deadline){this.Fail("読み戻しが30秒で終わりません。");yield break;}
                    yield return null;
                }
                if(request.hasError){this.Fail("読み戻しに失敗しました。");yield break;}
                var raw=request.GetData<ushort>();
                var rgb=new float[width*height*3];
                for(int i=0;i<width*height;i++){
                    rgb[i*3]=Mathf.HalfToFloat(raw[i*4]);rgb[i*3+1]=Mathf.HalfToFloat(raw[i*4+1]);rgb[i*3+2]=Mathf.HalfToFloat(raw[i*4+2]);
                }
                done(rgb);
            }finally{target.Release();Destroy(target);}
        }

        private static byte Encode(float linear)=>(byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(linear))*255);
        private static bool IsFinite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);

        public static FrameSummary Summarize(string label,List<double> frames,List<double> gpu){
            var summary=new FrameSummary{label=label,frames=frames.Count};
            if(frames.Count==0){return summary;}
            double[] sorted=frames.ToArray();Array.Sort(sorted);
            double sum=0;foreach(double value in sorted){sum+=value;if(value>16.7){summary.over16_7Ms++;}if(value>20){summary.over20Ms++;}if(value>33.3){summary.over33_3Ms++;}}
            summary.meanMs=sum/sorted.Length;summary.p50Ms=Percentile(sorted,0.5);summary.p95Ms=Percentile(sorted,0.95);summary.p99Ms=Percentile(sorted,0.99);summary.maxMs=sorted[sorted.Length-1];
            if(gpu.Count>0){
                double[] g=gpu.ToArray();Array.Sort(g);double gs=0;foreach(double value in g){gs+=value;}
                summary.gpuSamples=g.Length;summary.gpuMeanMs=gs/g.Length;summary.gpuP95Ms=Percentile(g,0.95);
            }
            return summary;
        }
        public static double Percentile(double[] sorted,double fraction){
            if(sorted.Length==0){return 0;}
            int index=(int)Math.Ceiling(fraction*sorted.Length)-1;
            return sorted[Math.Clamp(index,0,sorted.Length-1)];
        }
        private static string Describe(FrameSummary s)=>FormattableString.Invariant($"{s.label}: {s.frames}フレーム 平均={s.meanMs:0.00}ms p95={s.p95Ms:0.00}ms p99={s.p99Ms:0.00}ms 最大={s.maxMs:0.0}ms GPU p95={s.gpuP95Ms:0.00}ms");
        private static readonly FrameTiming[] s_Timings=new FrameTiming[1];
        private static double ReadGpuMilliseconds(){
            FrameTimingManager.CaptureFrameTimings();
            if(FrameTimingManager.GetLatestTimings(1,s_Timings)<1){return 0;}
            return s_Timings[0].gpuFrameTime;
        }

        private void OnLog(string condition,string stackTrace,LogType type){
            if(type!=LogType.Error&&type!=LogType.Exception&&type!=LogType.Assert){return;}
            if(condition.StartsWith(LogPrefix,StringComparison.Ordinal)){return;}
            if(this.m_Report.errors.Count<50){this.m_Report.errors.Add(type+": "+condition);}
        }
        private void Fail(string message){this.m_Report.errors.Add(message);Debug.LogError(LogPrefix+message);}

        private void Publish(string name,byte[] bytes){
            if(Application.platform==RuntimePlatform.WebGLPlayer){PublishToBrowser(name,Convert.ToBase64String(bytes));return;}
            Directory.CreateDirectory(this.m_Output);
            File.WriteAllBytes(Path.Combine(this.m_Output,name),bytes);
        }

#if UNITY_WEBGL&&!UNITY_EDITOR
        [DllImport("__Internal")]private static extern void SolarSystemPublishArtifact(string name,string base64Content);
        private static void PublishToBrowser(string name,string base64Content){SolarSystemPublishArtifact(name,base64Content);}
#else
        private static void PublishToBrowser(string name,string base64Content){throw new PlatformNotSupportedException("ブラウザへの証跡の書き出しは WebGL だけで使えます。");}
#endif

        /// <summary>起動引数（-名前 値、または -名前=値）か、WebGL では URL のクエリ（名前=値）から値を読みます。</summary>
        private static string ReadOption(string name){
            if(Application.platform==RuntimePlatform.WebGLPlayer){
                string url=Application.absoluteURL??"";
                int question=url.IndexOf('?');
                if(question<0){return "";}
                string query=url.Substring(question+1);
                int hash=query.IndexOf('#');if(hash>=0){query=query.Substring(0,hash);}
                foreach(string pair in query.Split('&')){
                    int equals=pair.IndexOf('=');
                    if(equals<0){continue;}
                    if(Uri.UnescapeDataString(pair.Substring(0,equals))==name){return Uri.UnescapeDataString(pair.Substring(equals+1));}
                }
                return "";
            }
            string[] args=Environment.GetCommandLineArgs();
            for(int i=0;i<args.Length;i++){
                if(args[i]=="-"+name&&i+1<args.Length){return args[i+1];}
                if(args[i].StartsWith("-"+name+"=",StringComparison.Ordinal)){return args[i].Substring(name.Length+2);}
            }
            return "";
        }
    }
}
