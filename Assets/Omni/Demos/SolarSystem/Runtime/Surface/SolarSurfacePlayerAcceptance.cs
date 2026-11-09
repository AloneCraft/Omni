using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using VirtualGeometry.World;

namespace Omni.SolarSystem.Surface{
    /// <summary>
    /// SolarSystem の地表（軌道から地上数 m まで）を、Player（Windows DX12 と WebGPU）で受け入れる。起動引数 <c>-solar-surface-acceptance 1</c>
    /// （WebGL は URL のクエリ <c>?solar-surface-acceptance=1</c>）があるときだけ動き、通常の再生には影響しない。
    /// 天体(起動引数 <c>-solar-surface-body 名前</c>、WebGL は <c>?solar-surface-body=名前</c>、既定は月)を 12R から地上 2 m まで 10 段階で撮り（各段階で地形の生成待ち・未準備が無くなるまで待つ）、続けて着陸（<see cref="SolarSystemDirector.BeginLanding"/>）を流して
    /// 目の高さで終わることを確かめる。判定: 地表の状態が段階の期待どおり（近い段階は Near）、描いた Cell が 1 以上、診断色（マゼンタ）が 0.5% 未満、画像に描画があること、
    /// 着陸が地面から目の高さで終わること、エラーログが無いこと。Editor 所有 Play の検証でも同じ本体を使う。
    /// 結果（report.json、step-*.png、complete.json）は Windows では <c>-solar-output</c>（無ければ persistentDataPath）へ、WebGL ではブラウザの
    /// globalThis.solarSystemArtifacts へ書く。実行中は垂直同期とフレーム数の制限を外す。
    /// </summary>
    public sealed class SolarSurfacePlayerAcceptance:MonoBehaviour{
        private const string LogPrefix="[SolarSystem地表受入] ";
        private static readonly DateTime Epoch=new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc);
        // 高度: 正ならメートル(地面から)、負なら赤道半径の倍数。見下ろし角(度、90 = 真下)。
        private static readonly (string Name,double Altitude,double Pitch)[] Steps={
            ("far-12R",-12,90),("orbit-4R",-4,90),("orbit-2R",-2,90),("orbit-0.3R",-0.3,60),
            ("alt-50km",50000,30),("alt-5km",5000,20),("alt-500m",500,15),("alt-50m",50,12),("alt-5m",5,10),("ground-2m",2,8),
        };
        private const double StepTimeoutSeconds=90,LandingTimeoutSeconds=360;
        private string m_Output="";
        private SolarBody m_Body=SolarBody.Moon;
        private Report m_Report;
#if UNITY_EDITOR
        private bool m_EditorOwned,m_EditorCompleted,m_EditorRestorePassed=true,m_EditorQualityOwned,m_EditorInputOwned;
        private int m_PreviousVsync,m_PreviousFrameRate;
        private bool m_PreviousInputSuppressed;
        private SolarSystemDirector m_EditorDirector;
        public bool EditorValidationCompleted=>this.m_EditorCompleted;
        public bool EditorValidationPassed=>this.m_EditorCompleted&&this.m_Report!=null&&this.m_Report.completed&&this.m_EditorRestorePassed;
        public bool EditorRestorePassed=>this.m_EditorRestorePassed;
        public static SolarSurfacePlayerAcceptance StartEditorValidation(SolarBody body,string output){
            if(!Application.isPlaying)throw new InvalidOperationException("Editor validation requires owned Play.");
            string ownedOutput=UnityEditor.SessionState.GetString("SolarSurfaceOwnedEditorGate.Output","");
            if(UnityEditor.SessionState.GetString("SolarSurfaceOwnedEditorGate.State","")!="entering"||string.IsNullOrEmpty(ownedOutput)||
                !string.Equals(Path.GetFullPath(output??""),Path.GetFullPath(Path.Combine(ownedOutput,"acceptance")),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Editor acceptance must be started by its owned gate.");
            bool regular=SolarSurfaceCatalog.TryGet(body,out var published)&&published!=null&&published.Ready;
            bool pendingStreamed=IsPendingEditorBody(body)&&SolarSurfaceCatalog.TryGetForBake(body,out var pendingDefinition)&&pendingDefinition!=null&&!pendingDefinition.Ready&&!pendingDefinition.LocalTerrain&&!SolarSurfaceCatalog.TryGet(body,out _);
            bool pendingLocal=IsPendingLocalEditorBody(body)&&SolarSurfaceCatalog.TryGetForBake(body,out var localDefinition)&&localDefinition!=null&&!localDefinition.Ready&&localDefinition.LocalTerrain&&!SolarSurfaceCatalog.TryGet(body,out _);
            if(regular){if(!SolarSurfaceCatalog.TryGet(body,out var ready)||!ready.Ready)throw new InvalidOperationException("Ready definition unavailable.");}
            else if(!pendingStreamed&&!pendingLocal)throw new InvalidOperationException("Pending definition is not in its type-specific editor whitelist.");
            var surfaces=FindObjectsByType<SolarSurfaceController>(FindObjectsInactive.Include);
            var directors=FindObjectsByType<SolarSystemDirector>(FindObjectsInactive.Include);
            if(surfaces.Length!=1||directors.Length!=1||!ReferenceEquals(directors[0].CameraController.Surface,surfaces[0])||!directors[0].CanLand(body))throw new InvalidOperationException("Owned surface definition was not installed.");
            if(string.IsNullOrWhiteSpace(output)||Directory.Exists(output)||File.Exists(output))throw new InvalidOperationException("A fresh output directory is required.");
            if(FindObjectsByType<SolarSurfacePlayerAcceptance>(FindObjectsInactive.Include).Length!=0)throw new InvalidOperationException("Acceptance host already exists.");
            Directory.CreateDirectory(output);
            var host=new GameObject("SolarSurfaceEditorValidation");
            try{
                var acceptance=host.AddComponent<SolarSurfacePlayerAcceptance>();
                acceptance.m_EditorOwned=true;acceptance.m_Body=body;acceptance.m_Output=output;
                return acceptance;
            }catch{Destroy(host);throw;}
        }
        private static bool IsPendingEditorBody(SolarBody body)=>body==SolarBody.Europa||body==SolarBody.Ganymede||body==SolarBody.Callisto||body==SolarBody.Enceladus||body==SolarBody.Tethys||body==SolarBody.Dione||body==SolarBody.Rhea||body==SolarBody.Iapetus||body==SolarBody.Ariel||body==SolarBody.Titania||body==SolarBody.Triton||body==SolarBody.Ceres||body==SolarBody.Pluto||body==SolarBody.Charon;
        private static bool IsPendingLocalEditorBody(SolarBody body)=>body==SolarBody.Io||body==SolarBody.Titan||body==SolarBody.Miranda||body==SolarBody.Umbriel||body==SolarBody.Oberon;
        private void RestoreEditorOwned(){
            if(!this.m_EditorOwned)return;
            if(this.m_EditorInputOwned){
                if(this.m_EditorDirector!=null&&this.m_EditorDirector.InputSuppressed){this.m_EditorDirector.InputSuppressed=this.m_PreviousInputSuppressed;}
                else{this.m_EditorRestorePassed=false;}
                this.m_EditorInputOwned=false;
            }
            if(this.m_EditorQualityOwned){
                if(QualitySettings.vSyncCount==0){QualitySettings.vSyncCount=this.m_PreviousVsync;}else{this.m_EditorRestorePassed=false;}
                if(Application.targetFrameRate==-1){Application.targetFrameRate=this.m_PreviousFrameRate;}else{this.m_EditorRestorePassed=false;}
                this.m_EditorQualityOwned=false;
            }
        }
        public bool CancelEditorValidation(){
            if(!this.m_EditorOwned)throw new InvalidOperationException("Not an owned Editor acceptance host.");
            this.StopAllCoroutines();Application.logMessageReceived-=this.OnLog;this.RestoreEditorOwned();
            if(!this.m_EditorCompleted&&this.m_Report!=null){
                this.m_Report.completed=false;
                if(this.m_Report.errors.Count==0){this.m_Report.errors.Add("Editor受入は完了前に中断されました。");}
                this.Publish("partial-report.json",System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(this.m_Report,true)));
            }
            return this.m_EditorRestorePassed;
        }
        private void OnDestroy(){Application.logMessageReceived-=this.OnLog;this.RestoreEditorOwned();}
#endif

        [Serializable]
        public sealed class StepSummary{
            public string name="";
            public double requestedAltitude;
            public double groundAltitudeMeters;
            public string state="";
            public string body="";
            public int drawnCells,notReadyCells,pendingCells,builtCells,poolUsed,poolCapacity,starvedRequests;
            public double litPercent,brightPercent,magentaPercent;
            public int projectionFrame=-1,renderFrame=-1,matchingRenderCallbacks;
            public double projectedCenterX,projectedCenterY,projectedRadiusPixels;
            public bool projectedVisible;
            public int stateSampleFrame=-1,readbackCompletedFrame=-1,lastSelectFrame=-1,offRenderFrame=-1,offCallbacks,isolatedLayer=-1;
            public int readbackOnCompletedFrame=-1,readbackOffCompletedFrame=-1;public bool readbackOnFailed,readbackOffFailed;
            public string captureOnId="",captureOffId="",captureTargetId="",offFile="",maskFile="",captureFailure="";
            public double contributionPercent;public bool captureRestored;
            public bool farBrgRebuild,brgCaptureSameGeneration,brgRestoreConfirmed;
            public int brgGenerationBefore=-1,brgGenerationOn=-1,brgGenerationOff=-1,brgGenerationRestored=-1;
            public string brgModeBefore="",brgModeOn="",brgModeOff="",brgModeAfter="",brgStateBefore="",brgStateAfter="",brgRebuildReason="",brgRestoreReason="",brgFailure="",targetPoseBefore="",targetPoseAfter="",sceneBefore="",sceneAfter="";
            public string cameraEntityId="",surfaceFailure="";
            public bool shadingValid,readinessValidated,readinessRootsReady,navigationReady,settled,cameraStillOwned;
            public int readinessDrawn,readinessUnavailable,readinessPending,readinessDescribeFailed;
            public long readinessDropped;
            public double waitedSeconds;
            public string cameraLogicalPosition="",cameraRotation="",motionStatus="";
            public double requestedSpeed,appliedSpeed,motionRate,predictionHorizonSeconds,readyMotionSeconds,nadirSourcePixelsEstimate,generationLatencySeconds;
            public int requiredDetailStage,predictionOwnedCells,predictionCapacity;
            public bool timedOut,passed;
            public string note="";
            public string file="";
        }

        [Serializable]
        public sealed class Report{
            public string runId="",platform="",graphicsDeviceType="",graphicsDeviceName="",unityVersion="",qualityLevel="",renderPipeline="";
            public string body="";
            public string packLocation="";
            public bool packsOverHttp;
            public int screenWidth,screenHeight;
            public List<StepSummary> steps=new List<StepSummary>();
            public bool landingBegun,landingEnded;
            public double landingFinalGroundAltitudeMeters,landingWallSeconds;
            public List<string> errors=new List<string>();
            public bool completed;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch(){
            if(Application.isEditor){return;}
            if(string.IsNullOrEmpty(ReadOption("solar-surface-acceptance"))){return;}
            string body=ReadOption("solar-surface-body");
            SolarBody parsed=SolarBody.Moon;
            if(!string.IsNullOrEmpty(body)&&!Enum.TryParse(body,true,out parsed)){Debug.LogError(LogPrefix+"天体名が分かりません: "+body);Application.Quit(2);return;}
            string output=ReadOption("solar-output");
            if(SolarBodies.HasRealShape(parsed)){SolarMeshPlayerAcceptance.StartPlayerValidation(parsed,output);return;}
            var host=new GameObject("SolarSurfacePlayerAcceptance");
            DontDestroyOnLoad(host);
            var acceptance=host.AddComponent<SolarSurfacePlayerAcceptance>();
            acceptance.m_Output=output;acceptance.m_Body=parsed;
        }

        private IEnumerator Start(){
            string runId=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
            this.m_Report=new Report{
                runId=runId,platform=Application.platform.ToString(),graphicsDeviceType=SystemInfo.graphicsDeviceType.ToString(),graphicsDeviceName=SystemInfo.graphicsDeviceName,
                unityVersion=Application.unityVersion,qualityLevel=QualitySettings.names[QualitySettings.GetQualityLevel()],body=this.m_Body.ToString(),
            };
            if(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline!=null){this.m_Report.renderPipeline=UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.name;}
            if(string.IsNullOrEmpty(this.m_Output)){this.m_Output=Path.Combine(Application.persistentDataPath,"SolarSurfaceAcceptance",runId);}
            Application.logMessageReceived+=this.OnLog;
#if UNITY_EDITOR
            if(this.m_EditorOwned){this.m_PreviousVsync=QualitySettings.vSyncCount;this.m_PreviousFrameRate=Application.targetFrameRate;this.m_EditorQualityOwned=true;}
#endif
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            Debug.Log(LogPrefix+"開始します。天体="+this.m_Body+" 描画API="+this.m_Report.graphicsDeviceType+" 品質="+this.m_Report.qualityLevel);

            SolarSystemDirector director=null;SolarSurfaceController surface=null;SolarSystemShading shading=null;
            for(int i=0;i<900&&(director==null||!director.Started||surface==null||shading==null);i++){
                director=FindAnyObjectByType<SolarSystemDirector>();surface=FindAnyObjectByType<SolarSurfaceController>();shading=FindAnyObjectByType<SolarSystemShading>();
                yield return null;
            }
            if(director==null||!director.Started||surface==null||shading==null){this.Fail("Director・地表の切替役・照明が揃いません。");}
            else{
#if UNITY_EDITOR
                if(this.m_EditorOwned){this.m_EditorDirector=director;this.m_PreviousInputSuppressed=director.InputSuppressed;this.m_EditorInputOwned=true;}
#endif
                director.InputSuppressed=true;
                director.SetEpoch(Epoch);
                director.Clock.SetPaused(true);
                this.m_Report.screenWidth=Screen.width;this.m_Report.screenHeight=Screen.height;
                for(int step=0;step<Steps.Length;step++){
                    yield return this.RunStep(director,surface,shading,step);
                    if(this.m_Report.errors.Count>0){break;}
                }
                if(this.m_Report.errors.Count==0){yield return this.Landing(director,surface);}
            }
            if(surface!=null&&surface.Streaming!=null){this.m_Report.packLocation=surface.Streaming.Location;this.m_Report.packsOverHttp=surface.Streaming.IsHttp;}
#if UNITY_EDITOR
            this.RestoreEditorOwned();
            if(this.m_EditorOwned&&!this.m_EditorRestorePassed){this.Fail("Editor が所有する設定の復元を確認できません。");}
#endif
            this.m_Report.completed=this.m_Report.errors.Count==0;
            Application.logMessageReceived-=this.OnLog;
            this.Publish("report.json",System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(this.m_Report,true)));
            this.Publish("complete.json",System.Text.Encoding.UTF8.GetBytes("{\"runId\":\""+runId+"\",\"completed\":"+(this.m_Report.completed?"true":"false")+"}"));
            Debug.Log(LogPrefix+"終了しました。成功="+this.m_Report.completed+" エラー="+this.m_Report.errors.Count+"件");
#if UNITY_EDITOR
            if(this.m_EditorOwned){this.m_EditorCompleted=true;yield break;}
#endif
            if(!Application.isEditor&&Application.platform!=RuntimePlatform.WebGLPlayer){Application.Quit(this.m_Report.completed?0:1);}
        }

        private IEnumerator RunStep(SolarSystemDirector director,SolarSurfaceController surface,SolarSystemShading shading,int index){
            var step=Steps[index];
            var summary=new StepSummary{name=step.Name,requestedAltitude=step.Altitude};
            double started=Time.realtimeSinceStartupAsDouble;
            int stable=0;
            // 10R より近い段階は、地形だけを描く状態（Near）まで待つ。遠い段階（12R）はメッシュ球のまま。
            bool expectNear=step.Altitude>-10;
            while(true){
                Place(director,shading,step,this.m_Body);
                yield return null;
                PlanetHeightTerrainSource terrain=surface.Terrain;
                bool settled=true;
                if(surface.State!=SolarSurfaceState.Far&&terrain!=null&&terrain.isActiveAndEnabled){
                    settled=terrain.PendingGeneration==0&&terrain.LastNotReadyCells==0&&terrain.CellsInFlight==0;
                }
                if(expectNear&&surface.State!=SolarSurfaceState.Near){settled=false;}
                stable=settled?stable+1:0;
                double waited=Time.realtimeSinceStartupAsDouble-started;
                if((stable>=10&&waited>1.5)||waited>StepTimeoutSeconds){summary.waitedSeconds=waited;summary.timedOut=waited>StepTimeoutSeconds&&!settled;break;}
            }
            Color32[] pixels=null,offPixels=null;
            int width=1280,height=720;
            var placement=new SolarSystemLabelPlacement[SolarBodies.Count];
            var renderCamera=director.RenderCamera;
            GameObject targetObject=expectNear?(surface.Terrain!=null?surface.Terrain.gameObject:null):
                (director.Bodies!=null&&(int)this.m_Body<director.Bodies.Length&&director.Bodies[(int)this.m_Body]!=null?director.Bodies[(int)this.m_Body].gameObject:null);
            yield return this.RenderPair(renderCamera,targetObject,width,height,(on,off)=>{pixels=on;offPixels=off;},()=>{
                summary.projectionFrame=Time.frameCount;
                SolarSystemLabelProjection.Project(director.CameraController.Position,director.CameraController.Rotation,director.RenderCamera.fieldOfView,width,height,director,placement);
                var projected=placement[(int)this.m_Body];
                summary.projectedVisible=projected.Visible;summary.projectedCenterX=projected.X;summary.projectedCenterY=projected.Y;summary.projectedRadiusPixels=projected.RadiusPixels;
            },frame=>{
                summary.renderFrame=frame;summary.matchingRenderCallbacks++;
                summary.stateSampleFrame=Time.frameCount;summary.cameraEntityId=renderCamera.GetEntityId().ToString();summary.cameraStillOwned=director.RenderCamera==renderCamera;
                var camera=director.CameraController;
                Double3 offset=SolarSystemMath.Difference(camera.Position,director.Position(this.m_Body));
                summary.groundAltitudeMeters=camera.AltitudeAbove(this.m_Body,offset,director);
                summary.state=surface.State.ToString();summary.body=surface.ActiveBody?.ToString()??"-";
                summary.surfaceFailure=surface.Failure??"";
                summary.shadingValid=shading!=null&&shading.isActiveAndEnabled&&shading.Valid;
                var readiness=surface.Readiness;
                summary.readinessValidated=readiness.Validated;summary.readinessRootsReady=readiness.RootsReady;
                summary.readinessDrawn=readiness.Drawn;summary.readinessUnavailable=readiness.Unavailable;
                summary.readinessPending=readiness.Pending;summary.readinessDropped=readiness.Dropped;summary.readinessDescribeFailed=readiness.DescribeFailed;
                summary.navigationReady=readiness.NavigationReady;summary.settled=readiness.Settled;
                // 撮影を行った同じrender callbackで、移動要求と実際に適用した速度を対応付ける。
                summary.cameraLogicalPosition=camera.Position.ToString();summary.cameraRotation=camera.Rotation.ToString("R");
                summary.requestedSpeed=camera.RequestedSpeed;summary.appliedSpeed=camera.LastSpeed;summary.motionRate=surface.Rate;
                summary.motionStatus=surface.MotionStatus??"";summary.predictionHorizonSeconds=surface.HorizonSeconds;summary.readyMotionSeconds=surface.ReadyMotionSeconds;
                summary.requiredDetailStage=surface.RequiredDetailStage;
                if(SolarSurfaceCatalog.TryGet(this.m_Body,out var definition)){
                    // 真下を見た場合の推定値。斜面の実際の拡大率はShaderの画素微分で決める。
                    double projection=height/(2*Math.Tan(renderCamera.fieldOfView*Math.PI/360));
                    summary.nadirSourcePixelsEstimate=definition.SourceAlbedoMeters*projection/Math.Max(.001,summary.groundAltitudeMeters);
                }
                var t=surface.Terrain;
                if(t!=null&&t.isActiveAndEnabled){
                    summary.lastSelectFrame=t.LastSelectFrame;summary.drawnCells=t.LastDrawnCells;summary.notReadyCells=t.LastNotReadyCells;summary.pendingCells=t.PendingGeneration;summary.builtCells=t.BuiltCells;
                    summary.poolUsed=t.UsedSlots;summary.poolCapacity=t.PoolCapacity;summary.starvedRequests=t.StarvedRequests;
                    summary.predictionOwnedCells=t.PredictionOwnedCells;summary.predictionCapacity=t.PredictionCapacity;summary.generationLatencySeconds=t.LastPredictionLatencySeconds;
                }
            },summary,!expectNear);
            summary.readbackCompletedFrame=Time.frameCount;
            int lit=0,bright=0,magenta=0;double count=width*height;
            if(pixels!=null){
                foreach(Color32 p in pixels){
                    if(p.r>200&&p.b>200&&p.g<40){magenta++;continue;}
                    int sum=p.r+p.g+p.b;
                    if(sum>=24){lit++;}
                    if(sum>=240){bright++;}
                }
                var png=new Texture2D(width,height,TextureFormat.RGBA32,false);
                try{png.SetPixels32(pixels);png.Apply(false);summary.file="step-"+index.ToString("00",CultureInfo.InvariantCulture)+"-"+step.Name+".png";this.Publish(summary.file,png.EncodeToPNG());}
                finally{Destroy(png);}
            }
            summary.litPercent=100.0*lit/count;summary.brightPercent=100.0*bright/count;summary.magentaPercent=100.0*magenta/count;
            bool[] contribution=null;
            if(pixels!=null&&offPixels!=null&&pixels.Length==offPixels.Length){
                contribution=new bool[pixels.Length];var maskPixels=new Color32[pixels.Length];int changed=0;
                for(int i=0;i<pixels.Length;i++){var a=pixels[i];var b=offPixels[i];bool different=SolarSurfaceContribution.Changed(a.r,a.g,a.b,b.r,b.g,b.b);contribution[i]=different;if(different)changed++;maskPixels[i]=different?new Color32(255,255,255,255):new Color32(0,0,0,255);}
                summary.contributionPercent=100.0*changed/count;
                string prefix="step-"+index.ToString("00",CultureInfo.InvariantCulture)+"-"+step.Name;
                summary.offFile=prefix+"-off.png";summary.maskFile=prefix+"-mask.png";
                this.PublishPng(summary.offFile,offPixels,width,height);this.PublishPng(summary.maskFile,maskPixels,width,height);
            }
            var reasons=new List<string>();
            if(!summary.captureRestored||summary.offCallbacks<1||summary.offRenderFrame!=summary.renderFrame||!summary.brgCaptureSameGeneration||contribution==null||!string.IsNullOrEmpty(summary.captureFailure)){reasons.Add("対象 on/off 描画または復元を確認できません: "+summary.captureFailure);}
            if(index>=3&&summary.contributionPercent<20){reasons.Add("対象の画素寄与が20%未満です");}
            if(summary.projectionFrame<0||summary.matchingRenderCallbacks==0||summary.renderFrame!=summary.projectionFrame||summary.stateSampleFrame!=summary.renderFrame||string.IsNullOrEmpty(summary.cameraEntityId)||!summary.cameraStillOwned){reasons.Add("同一カメラ・対象テクスチャの描画を同フレームに確認できません");}
            if(summary.timedOut){reasons.Add("落ち着きません");}
            if(expectNear&&summary.state!=SolarSurfaceState.Near.ToString()){reasons.Add("状態が Near ではありません("+summary.state+")");}
            if(expectNear&&summary.drawnCells<1){reasons.Add("描いた Cell が 0");}
            if(!expectNear&&summary.state==SolarSurfaceState.Near.ToString()){reasons.Add("遠い段階で地形だけを描いています");}
            if(summary.magentaPercent>=0.5){reasons.Add("診断色が "+summary.magentaPercent.ToString("0.00",CultureInfo.InvariantCulture)+"%");}
            // 明るい画素の割合は診断値。遠景は投影領域の連結成分、近景は Near と lit の条件で描画を確認する。
            // 画面の大半を地面が占めるのは 1R より近い段階だけ。4R・2R では小さな天体(水星)の円板が画面の 8% ほどで、画質(WebGPU の Mobile)でも割合が変わる。
            if(index>=3&&summary.litPercent<20){reasons.Add("描画が "+summary.litPercent.ToString("0.0",CultureInfo.InvariantCulture)+"% しかありません");}
            if(index<3){
                var projected=placement[(int)this.m_Body];
                bool targetVisible=summary.projectionFrame>=0&&summary.matchingRenderCallbacks>0&&summary.projectionFrame==summary.renderFrame&&projected.Visible&&SolarSurfaceVisibility.SupportsTarget(contribution,width,height,projected.X,projected.Y,projected.RadiusPixels);
                if(!targetVisible){reasons.Add("投影位置の円板描画を確認できません");}
            }
            if(!string.IsNullOrEmpty(summary.surfaceFailure)){reasons.Add("地表が無効です: "+summary.surfaceFailure);}
            summary.passed=reasons.Count==0;summary.note=string.Join(" / ",reasons);
            this.m_Report.steps.Add(summary);
#if UNITY_EDITOR
            if(this.m_EditorOwned){this.Publish("partial-report.json",System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(this.m_Report,true)));}
#endif
            Debug.Log(LogPrefix+"段階 "+index+" "+step.Name+": 合格="+summary.passed+" 状態="+summary.state+" 地面からの高度="+summary.groundAltitudeMeters.ToString("0.###",CultureInfo.InvariantCulture)+" m Cell="+summary.drawnCells+" 描画="+summary.litPercent.ToString("0.0",CultureInfo.InvariantCulture)+"% "+summary.note);
            if(!summary.passed){this.Fail("段階 "+step.Name+" の検査に失敗しました: "+summary.note);}
        }

        // 太陽高度 約 35° の昼側の地点の真上（Editor の batch 確認と同じ姿勢）。高い段階は天体の中心を見る。
        private static void Place(SolarSystemDirector director,SolarSystemShading shading,(string Name,double Altitude,double Pitch) step,SolarBody body){
            Vector4 sun=shading.Data.Sun[(int)body];
            Double3 sunLocal=new Double3(sun.x,sun.y,sun.z).Normalized;
            Double3 side=Double3.Cross(sunLocal,new Double3(0,1,0));
            if(side.Length<1e-6){side=new Double3(1,0,0);}
            side=side.Normalized;
            double tilt=55*Math.PI/180;
            Double3 up=(sunLocal*Math.Cos(tilt)+Double3.Cross(side,sunLocal).Normalized*Math.Sin(tilt)).Normalized;
            Double3 east=Double3.Cross(new Double3(0,1,0),up);
            if(east.Length<1e-6){east=new Double3(1,0,0);}
            east=east.Normalized;
            double pitch=step.Pitch*Math.PI/180;
            Double3 forward=(east*Math.Cos(pitch)-up*Math.Sin(pitch)).Normalized;
            Double3 cameraUp=(up*Math.Cos(pitch)+east*Math.Sin(pitch)).Normalized;
            double radius=director.Radius(body);
            double altitude=step.Altitude>0?step.Altitude:-step.Altitude*radius;
            director.CameraController.PlaceOnSurface(body,up,altitude,forward,cameraUp,director);
        }

        private IEnumerator Landing(SolarSystemDirector director,SolarSurfaceController surface){
            // 月は地球から、他の天体はその天体から 4 半径の所から始める(飛んで行く経路を含めて確かめる)。
            SolarBody origin=this.m_Body==SolarBody.Moon?SolarBody.Earth:this.m_Body;
            director.CameraController.PlaceRelative(origin,new Double3(0,0,-4*director.Radius(origin)),director);
            if(!director.CanLand(this.m_Body)){this.Fail(this.m_Body+" に着陸できません（地表の問い合わせ口がありません）。");yield break;}
            director.BeginLanding(this.m_Body);
            this.m_Report.landingBegun=true;
            double started=Time.realtimeSinceStartupAsDouble;
            while(director.LandingBody.HasValue){
                if(Time.realtimeSinceStartupAsDouble-started>LandingTimeoutSeconds){this.Fail("着陸が "+LandingTimeoutSeconds+" 秒で終わりません（進み "+director.LandingElapsedSeconds.ToString("0.0",CultureInfo.InvariantCulture)+" s）。");yield break;}
                yield return null;
            }
            for(int i=0;i<30;i++){yield return null;}
            this.m_Report.landingWallSeconds=Time.realtimeSinceStartupAsDouble-started;
            SolarSystemCameraController camera=director.CameraController;
            Double3 offset=SolarSystemMath.Difference(camera.Position,director.Position(this.m_Body));
            double altitude=camera.AltitudeAbove(this.m_Body,offset,director);
            this.m_Report.landingFinalGroundAltitudeMeters=altitude;
            this.m_Report.landingEnded=altitude<surface.EyeHeightMeters+3&&altitude>surface.EyeHeightMeters-0.5&&surface.State==SolarSurfaceState.Near;
            Debug.Log(LogPrefix+"着陸: 最後の地面からの高度="+altitude.ToString("0.###",CultureInfo.InvariantCulture)+" m 状態="+surface.State+" 所要="+this.m_Report.landingWallSeconds.ToString("0.0",CultureInfo.InvariantCulture)+" s");
            if(!this.m_Report.landingEnded){this.Fail("着陸が地面の目の高さで終わっていません（高度 "+altitude.ToString("0.###",CultureInfo.InvariantCulture)+" m、状態 "+surface.State+"）。");}
        }

        private void PublishPng(string name,Color32[] pixels,int width,int height){
            var image=new Texture2D(width,height,TextureFormat.RGBA32,false);
            try{image.SetPixels32(pixels);image.Apply(false);this.Publish(name,image.EncodeToPNG());}finally{Destroy(image);}
        }
        private static int UnusedLayer(){
            var used=new bool[32];foreach(GameObject g in FindObjectsByType<GameObject>(FindObjectsInactive.Include)){if(g.scene.IsValid())used[g.layer]=true;}
            for(int i=8;i<32;i++)if(!used[i])return i;return -1;
        }
        // 同frameに2回描いてから非同期readback。onのみがsnapshotを更新する。
        private IEnumerator RenderPair(Camera camera,GameObject targetObject,int width,int height,Action<Color32[],Color32[]> done,Action beforeRender,Action<int> observedRender,StepSummary summary,bool farBody){
            if(camera==null||targetObject==null){summary.captureFailure="target/camera unavailable";yield break;}
            int layer=UnusedLayer(),oldLayer=targetObject.layer,oldMask=camera.cullingMask;
            if(layer<0||(oldMask&(1<<oldLayer))==0){summary.captureFailure="unused layer unavailable or target culled";yield break;}
            foreach(Light light in FindObjectsByType<Light>(FindObjectsInactive.Exclude))if((light.cullingMask&(1<<layer))==0){summary.captureFailure="light excludes isolated layer";yield break;}
            summary.isolatedLayer=layer;summary.captureTargetId=targetObject.GetEntityId().ToString();
            summary.brgModeBefore=Omni.BatchRendering.RadialBatchRendererRegistry.Mode.ToString();
            summary.brgStateBefore=Omni.BatchRendering.RadialSceneBatchRendererService.BackendState.ToString();
            summary.brgGenerationBefore=Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration;
            summary.farBrgRebuild=farBody&&Omni.BatchRendering.RadialSceneBatchRendererService.IsActive;
            var logicalPose=targetObject.GetComponent<Omni.Logical.Transform>();
            summary.targetPoseBefore=logicalPose!=null?JsonUtility.ToJson(logicalPose):"Unavailable";
            summary.sceneBefore=targetObject.scene.handle.GetRawData().ToString();
            var on=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default){name="SolarSurfaceContributionOn"};
            var off=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default){name="SolarSurfaceContributionOff"};
            RenderTexture previous=camera.targetTexture;
            try{
                if(!on.Create()||!off.Create()){summary.captureFailure="render texture creation failed";yield break;}
                summary.captureOnId=on.GetEntityId().ToString();summary.captureOffId=off.GetEntityId().ToString();
                void OnRendered(UnityEngine.Rendering.ScriptableRenderContext context,Camera rendered){
                    if(rendered!=camera)return;
                    if(rendered.targetTexture==on){summary.brgGenerationOn=Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration;summary.brgModeOn=Omni.BatchRendering.RadialBatchRendererRegistry.Mode.ToString();observedRender(Time.frameCount);}
                    else if(rendered.targetTexture==off){summary.brgGenerationOff=Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration;summary.brgModeOff=Omni.BatchRendering.RadialBatchRendererRegistry.Mode.ToString();summary.offRenderFrame=Time.frameCount;summary.offCallbacks++;}
                }
                UnityEngine.Rendering.RenderPipelineManager.endCameraRendering+=OnRendered;
                try{
                    targetObject.layer=layer;
                    if(summary.farBrgRebuild){
                        try{
                            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
                            Omni.BatchRendering.RadialSceneBatchRendererService.ProcessPendingChanges();
                            summary.brgRebuildReason=Omni.BatchRendering.RadialSceneBatchRendererService.LastRebuildReasons.ToString();
                            summary.brgFailure=Omni.BatchRendering.RadialSceneBatchRendererService.LastFailureReason;
                        }catch(Exception e){summary.captureFailure="isolated layer rebuild exception: "+e.Message;}
                        if(!string.IsNullOrEmpty(summary.captureFailure))yield break;
                        if(!Omni.BatchRendering.RadialSceneBatchRendererService.IsActive||Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration==summary.brgGenerationBefore||
                            Omni.BatchRendering.RadialBatchRendererRegistry.Mode.ToString()!=summary.brgModeBefore||!string.IsNullOrEmpty(summary.brgFailure)||
                            (Omni.BatchRendering.RadialSceneBatchRendererService.LastRebuildReasons&Omni.BatchRendering.RadialSceneBatchRebuildReason.ExplicitRequest)==0){
                            summary.captureFailure="isolated layer BRG rebuild unavailable";yield break;
                        }
                    }
                    camera.cullingMask=oldMask|(1<<layer);camera.targetTexture=on;beforeRender();camera.Render();
                    camera.cullingMask=oldMask&~(1<<layer);camera.targetTexture=off;camera.Render();
                    summary.brgCaptureSameGeneration=summary.brgGenerationOn>=0&&summary.brgGenerationOn==summary.brgGenerationOff&&summary.brgGenerationOff==Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration&&summary.brgModeOn==summary.brgModeBefore&&summary.brgModeOff==summary.brgModeBefore;
                }finally{
                    UnityEngine.Rendering.RenderPipelineManager.endCameraRendering-=OnRendered;
                    camera.targetTexture=previous;camera.cullingMask=oldMask;targetObject.layer=oldLayer;
                    if(summary.farBrgRebuild){
                        try{
                            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
                            Omni.BatchRendering.RadialSceneBatchRendererService.ProcessPendingChanges();
                            summary.brgRestoreReason=Omni.BatchRendering.RadialSceneBatchRendererService.LastRebuildReasons.ToString();
                            summary.brgFailure=Omni.BatchRendering.RadialSceneBatchRendererService.LastFailureReason;
                        }catch(Exception e){summary.brgFailure="restore rebuild exception: "+e.Message;summary.captureFailure=summary.brgFailure;}
                    }
                    summary.brgGenerationRestored=Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration;
                    summary.brgModeAfter=Omni.BatchRendering.RadialBatchRendererRegistry.Mode.ToString();summary.brgStateAfter=Omni.BatchRendering.RadialSceneBatchRendererService.BackendState.ToString();
                    summary.targetPoseAfter=logicalPose!=null?JsonUtility.ToJson(logicalPose):"Unavailable";summary.sceneAfter=targetObject.scene.handle.GetRawData().ToString();
                    summary.brgRestoreConfirmed=!summary.farBrgRebuild||(Omni.BatchRendering.RadialSceneBatchRendererService.IsActive&&summary.brgGenerationRestored!=summary.brgGenerationOn&&summary.brgGenerationRestored!=summary.brgGenerationBefore&&string.IsNullOrEmpty(summary.brgFailure)&&
                        (Omni.BatchRendering.RadialSceneBatchRendererService.LastRebuildReasons&Omni.BatchRendering.RadialSceneBatchRebuildReason.ExplicitRequest)!=0);
                    summary.captureRestored=camera.targetTexture==previous&&camera.cullingMask==oldMask&&targetObject.layer==oldLayer&&summary.brgModeBefore==summary.brgModeAfter&&summary.sceneBefore==summary.sceneAfter&&summary.targetPoseBefore!="Unavailable"&&summary.targetPoseBefore==summary.targetPoseAfter&&summary.brgRestoreConfirmed;
                }
                // A readback result is valid only in its completion frame. Copy each result before waiting for its partner.
                Color32[] onPixels=null,offPixels=null;bool onDone=false,offDone=false;string onError="",offError="";
                UnityEngine.Rendering.AsyncGPUReadback.Request(on,0,TextureFormat.RGBA32,request=>{
                    summary.readbackOnCompletedFrame=Time.frameCount;
                    try{summary.readbackOnFailed=request.hasError;if(!request.hasError)onPixels=request.GetData<Color32>().ToArray();}
                    catch(Exception error){summary.readbackOnFailed=true;onError=error.Message;}
                    finally{onDone=true;}
                });
                UnityEngine.Rendering.AsyncGPUReadback.Request(off,0,TextureFormat.RGBA32,request=>{
                    summary.readbackOffCompletedFrame=Time.frameCount;
                    try{summary.readbackOffFailed=request.hasError;if(!request.hasError)offPixels=request.GetData<Color32>().ToArray();}
                    catch(Exception error){summary.readbackOffFailed=true;offError=error.Message;}
                    finally{offDone=true;}
                });
                double deadline=Time.realtimeSinceStartupAsDouble+30;
                while(!onDone||!offDone){if(Time.realtimeSinceStartupAsDouble>deadline){summary.captureFailure="on/off readback timeout";yield break;}yield return null;}
                if(summary.readbackOnFailed||summary.readbackOffFailed){summary.captureFailure="on/off readback failed: on="+summary.readbackOnFailed+" "+onError+"; off="+summary.readbackOffFailed+" "+offError;yield break;}
                done(onPixels,offPixels);
            }finally{on.Release();Destroy(on);off.Release();Destroy(off);}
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
        // 既存の SolarSystemPlayerAcceptance と同じ jslib（globalThis.solarSystemArtifacts へ書く）。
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
