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
    /// <summary>実形状 3 体の明示 Player / 所有 Editor Play 受入。描画寄与と接地を別々に確認する。</summary>
    public sealed class SolarMeshPlayerAcceptance:MonoBehaviour{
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
        private float m_DiagnosticNear;private bool m_DiagnosticObservationPassed;
        private string m_ExpectedIdentity;private long m_ExpectedGeneration;
#if UNITY_EDITOR
        private bool m_EditorOwned,m_EditorCompleted,m_EditorRestorePassed=true,m_EditorQualityOwned,m_EditorInputOwned;
        private int m_PreviousVsync,m_PreviousFrameRate;
        private bool m_PreviousInputSuppressed;
        private SolarSystemDirector m_EditorDirector;
        public bool EditorValidationCompleted=>this.m_EditorCompleted;
        public bool EditorValidationPassed=>this.m_EditorCompleted&&this.m_Report!=null&&(this.m_DiagnosticNear>0?this.m_DiagnosticObservationPassed:this.m_Report.completed)&&this.m_EditorRestorePassed;
        public bool EditorRestorePassed=>this.m_EditorRestorePassed;
        public static SolarMeshPlayerAcceptance StartEditorValidation(SolarBody body,string output,float diagnosticNearClip=0f){
            if(diagnosticNearClip!=0f&&(body!=SolarBody.Mimas||Math.Abs(diagnosticNearClip-.003f)>1e-7f))throw new InvalidOperationException("Invalid diagnostic near.");
            if(!Application.isPlaying)throw new InvalidOperationException("Editor validation requires owned Play.");
            string ownedOutput=UnityEditor.SessionState.GetString("SolarMeshOwnedEditorGate.Output","");
            if(UnityEditor.SessionState.GetString("SolarMeshOwnedEditorGate.State","")!="entering"||string.IsNullOrEmpty(ownedOutput)||
                !string.Equals(Path.GetFullPath(output??""),Path.GetFullPath(Path.Combine(ownedOutput,"acceptance")),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Editor acceptance must be started by its owned gate.");
            if(body!=SolarBody.Phobos&&body!=SolarBody.Deimos&&body!=SolarBody.Mimas)throw new InvalidOperationException("Unsupported mesh body.");
            var surfaces=FindObjectsByType<SolarSurfaceController>(FindObjectsInactive.Include);
            var directors=FindObjectsByType<SolarSystemDirector>(FindObjectsInactive.Include);
            if(surfaces.Length!=1||directors.Length!=1||!ReferenceEquals(directors[0].CameraController.Surface,surfaces[0])||!directors[0].CanLand(body))throw new InvalidOperationException("Owned surface definition was not installed.");
            if(string.IsNullOrWhiteSpace(output)||Directory.Exists(output)||File.Exists(output))throw new InvalidOperationException("A fresh output directory is required.");
            if(FindObjectsByType<SolarMeshPlayerAcceptance>(FindObjectsInactive.Include).Length!=0)throw new InvalidOperationException("Acceptance host already exists.");
            Directory.CreateDirectory(output);
            var host=new GameObject("SolarMeshEditorValidation");
            try{
                var acceptance=host.AddComponent<SolarMeshPlayerAcceptance>();
                acceptance.m_EditorOwned=true;acceptance.m_Body=body;acceptance.m_Output=output;acceptance.m_DiagnosticNear=diagnosticNearClip;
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
            public double litPercent,brightPercent,magentaPercent;
            public int projectionFrame=-1,renderFrame=-1,matchingRenderCallbacks;
            public double projectedCenterX,projectedCenterY,projectedRadiusPixels;
            public bool projectedVisible;
            public int stateSampleFrame=-1,readbackCompletedFrame=-1,offRenderFrame=-1,offCallbacks,isolatedLayer=-1;
            public int readbackOnCompletedFrame=-1,readbackOffCompletedFrame=-1;public bool readbackOnFailed,readbackOffFailed;
            public string captureOnId="",captureOffId="",captureTargetId="",offFile="",maskFile="",captureFailure="";
            public double contributionPercent;public bool captureRestored;
            public bool nearDiagnostic,diagnosticRestored,diagnosticMappingSame;public float nearOriginal,nearRequested,nearBaselineCallback,nearOnCallback,nearOffCallback,projectionNearBaseline,projectionNearOn,projectionNearOff,logScaleBaseline,logScaleOn,logScaleOff;public Vector4 curveBaseline,curveOn,curveOff,stateBaseline,stateOn,stateOff;
            public string meshIdentity="",meshScale="",meshHit="",meshFailure="";public long meshGeneration;public int meshVertices,meshIndices;public double meshRadius;
            public bool fixtureValid,fixtureFar;public double fixtureRadius,fixtureAltitude,fixtureRatio,fixturePitchDegrees,fixtureHorizonDegrees;
            public double[] fixtureUp,fixtureEast,cameraBodyOffset,cameraBodyForward,cameraBodyUp,cameraBodyRight;public float cameraFovY,cameraNear,cameraFar;public int captureWidth,captureHeight;
            public bool farBrgRebuild,brgCaptureSameGeneration,brgRestoreConfirmed;
            public int brgGenerationBefore=-1,brgGenerationOn=-1,brgGenerationOff=-1,brgGenerationRestored=-1;
            public string brgModeBefore="",brgModeOn="",brgModeOff="",brgModeAfter="",brgStateBefore="",brgStateAfter="",brgRebuildReason="",brgRestoreReason="",brgFailure="",targetPoseBefore="",targetPoseAfter="",sceneBefore="",sceneAfter="";
            public string cameraEntityId="",surfaceFailure="";
            public bool shadingValid,navigationReady,settled,cameraStillOwned;
            public double waitedSeconds;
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
            public bool diagnosticOnly,diagnosticObservationPassed;public float diagnosticNearClip;
            public bool landingBegun,landingEnded;
            public string landingMeshIdentity="",landingMeshHit="",landingFailure="";public long landingMeshGeneration;public double landingMeshRadius;
            public double landingFinalGroundAltitudeMeters,landingWallSeconds;
            public List<string> errors=new List<string>();
            public bool completed;
        }

        // 既存の明示 surface acceptance の起動口からだけ呼ぶ。
        internal static void StartPlayerValidation(SolarBody body,string output){
            if(Application.isEditor||!SolarBodies.HasRealShape(body))throw new InvalidOperationException("Player mesh validation requires an explicitly selected real-shape body.");
            var host=new GameObject("SolarMeshPlayerAcceptance");DontDestroyOnLoad(host);
            try{var acceptance=host.AddComponent<SolarMeshPlayerAcceptance>();acceptance.m_Body=body;acceptance.m_Output=output??"";}
            catch{Destroy(host);throw;}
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
            this.m_DiagnosticObservationPassed=this.m_Report.errors.Count==0;
            this.m_Report.diagnosticOnly=this.m_DiagnosticNear>0;this.m_Report.diagnosticNearClip=this.m_DiagnosticNear;this.m_Report.diagnosticObservationPassed=this.m_DiagnosticNear>0&&this.m_DiagnosticObservationPassed;
            this.m_Report.completed=this.m_DiagnosticNear==0&&this.m_DiagnosticObservationPassed;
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
            // 同じ実 mesh の接地準備を自然フレームで確認する。
            while(true){
                summary.fixtureValid=Place(director,surface,shading,step,this.m_Body,summary);
                yield return null;
                bool settled=summary.fixtureValid&&surface.IsSurfaceBody(this.m_Body)&&surface.NavigationReady;
                stable=settled?stable+1:0;
                double waited=Time.realtimeSinceStartupAsDouble-started;
                if((stable>=10&&waited>1.5)||waited>StepTimeoutSeconds){summary.waitedSeconds=waited;summary.timedOut=waited>StepTimeoutSeconds&&!settled;break;}
            }
            Color32[] pixels=null,offPixels=null;
            int width=1280,height=720;
            var placement=new SolarSystemLabelPlacement[SolarBodies.Count];
            var renderCamera=director.RenderCamera;
            GameObject targetObject=director.Bodies!=null&&(int)this.m_Body<director.Bodies.Length&&director.Bodies[(int)this.m_Body]!=null?director.Bodies[(int)this.m_Body].gameObject:null;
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
                summary.state=surface.State.ToString();summary.body=this.m_Body.ToString();
                var snapshot=surface.MeshDiagnostic(this.m_Body);
                if(snapshot!=null){summary.meshIdentity=snapshot.Identity;summary.meshGeneration=snapshot.Generation;summary.meshVertices=snapshot.VertexCount;summary.meshIndices=snapshot.IndexCount;summary.meshScale=snapshot.Scale;}
                var inverse=director.BodyToWorld(this.m_Body).Transposed;
                var local=inverse*offset;
                Vector3 wf=renderCamera.transform.forward,wu=renderCamera.transform.up,wr=renderCamera.transform.right;
                Double3 f=inverse*new Double3(wf.x,wf.y,wf.z),u=inverse*new Double3(wu.x,wu.y,wu.z),r=inverse*new Double3(wr.x,wr.y,wr.z);
                summary.cameraBodyOffset=new[]{local.X,local.Y,local.Z};summary.cameraBodyForward=new[]{f.X,f.Y,f.Z};summary.cameraBodyUp=new[]{u.X,u.Y,u.Z};summary.cameraBodyRight=new[]{r.X,r.Y,r.Z};
                summary.cameraFovY=renderCamera.fieldOfView;summary.cameraNear=renderCamera.nearClipPlane;summary.cameraFar=renderCamera.farClipPlane;summary.captureWidth=width;summary.captureHeight=height;
                summary.meshHit=surface.SampleMesh(this.m_Body,local,out summary.meshRadius).ToString();summary.meshFailure=surface.MeshFailureReason(this.m_Body)??"";
                summary.surfaceFailure=surface.Failure??"";
                summary.shadingValid=shading!=null&&shading.isActiveAndEnabled&&shading.Valid;
                summary.navigationReady=surface.NavigationReady;summary.settled=surface.Settled;
            },summary,true);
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
            if(string.IsNullOrEmpty(this.m_ExpectedIdentity)){this.m_ExpectedIdentity=summary.meshIdentity;this.m_ExpectedGeneration=summary.meshGeneration;}
            if(string.IsNullOrEmpty(summary.meshIdentity)||summary.meshIdentity!=this.m_ExpectedIdentity||summary.meshGeneration!=this.m_ExpectedGeneration){reasons.Add("mesh snapshot identity/generation changed");}
            if(summary.nearDiagnostic&&(!summary.diagnosticRestored||!summary.diagnosticMappingSame)){reasons.Add("診断 near または Radial mapping を確認できません");}
            if(!summary.captureRestored||summary.offCallbacks<1||summary.offRenderFrame!=summary.renderFrame||!summary.brgCaptureSameGeneration||contribution==null||!string.IsNullOrEmpty(summary.captureFailure)){reasons.Add("対象 on/off 描画または復元を確認できません: "+summary.captureFailure);}
            if(!summary.fixtureFar&&summary.contributionPercent<20){reasons.Add("対象の画素寄与が20%未満です");}
            if(summary.projectionFrame<0||summary.matchingRenderCallbacks==0||summary.renderFrame!=summary.projectionFrame||summary.stateSampleFrame!=summary.renderFrame||string.IsNullOrEmpty(summary.cameraEntityId)||!summary.cameraStillOwned){reasons.Add("同一カメラ・対象テクスチャの描画を同フレームに確認できません");}
            if(summary.timedOut){reasons.Add("落ち着きません");}
            if(!summary.fixtureValid){reasons.Add("実 Hit に基づく撮影姿勢を取得できません");}
            if(!summary.navigationReady||summary.meshHit!="Hit"||string.IsNullOrEmpty(summary.meshIdentity)||summary.meshGeneration<=0||summary.meshVertices<3||summary.meshIndices<3){reasons.Add("mesh 接地と同一 snapshot を確認できません");}


            if(summary.magentaPercent>=0.5){reasons.Add("診断色が "+summary.magentaPercent.ToString("0.00",CultureInfo.InvariantCulture)+"%");}
            // 明るい画素の割合は診断値。遠景は対象寄与の投影領域、近景は対象寄与と lit を確認する。
            // 遠景は円板の投影を検査し、近景は画面内の地面寄与を検査する。
            if(!summary.fixtureFar&&summary.litPercent<20){reasons.Add("描画が "+summary.litPercent.ToString("0.0",CultureInfo.InvariantCulture)+"% しかありません");}
            if(summary.fixtureFar){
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
            Debug.Log(LogPrefix+"段階 "+index+" "+step.Name+": 合格="+summary.passed+" 状態="+summary.state+" 地面からの高度="+summary.groundAltitudeMeters.ToString("0.###",CultureInfo.InvariantCulture)+" m meshHit="+summary.meshHit+" 描画="+summary.litPercent.ToString("0.0",CultureInfo.InvariantCulture)+"% "+summary.note);
            if(!summary.passed){this.Fail("段階 "+step.Name+" の検査に失敗しました: "+summary.note);}
        }

        // 太陽高度 約 35° の昼側の地点の真上（Editor の batch 確認と同じ姿勢）。高い段階は天体の中心を見る。
        private static bool Place(SolarSystemDirector director,SolarSurfaceController surface,SolarSystemShading shading,(string Name,double Altitude,double Pitch) step,SolarBody body,StepSummary summary){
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
            var hit=surface.SampleMesh(body,up,out double hitRadius);
            double altitude=step.Altitude>0?step.Altitude:-step.Altitude*director.Radius(body);
            if(hit!=SolarMeshGroundStatus.Hit||!double.IsFinite(hitRadius)||hitRadius<=0||!double.IsFinite(altitude)||altitude<0)return false;
            double ratio=altitude/hitRadius;
            double horizon=Math.Acos(Math.Clamp(hitRadius/(hitRadius+altitude),-1,1))*180/Math.PI;
            bool far=ratio>=2;
            double pitchDegrees=far?90:Math.Min(90,Math.Max(step.Pitch,horizon+10));
            double pitch=pitchDegrees*Math.PI/180;
            Double3 forward=(east*Math.Cos(pitch)-up*Math.Sin(pitch)).Normalized;
            Double3 cameraUp=(up*Math.Cos(pitch)+east*Math.Sin(pitch)).Normalized;
            summary.fixtureUp=new[]{up.X,up.Y,up.Z};summary.fixtureEast=new[]{east.X,east.Y,east.Z};
            summary.fixtureRadius=hitRadius;summary.fixtureAltitude=altitude;summary.fixtureRatio=ratio;summary.fixtureFar=far;summary.fixturePitchDegrees=pitchDegrees;summary.fixtureHorizonDegrees=horizon;
            director.CameraController.PlaceOnSurface(body,up,altitude,forward,cameraUp,director);
            return true;
        }

        private IEnumerator Landing(SolarSystemDirector director,SolarSurfaceController surface){
            // 対象の 4 半径の所から着陸を開始する。
            SolarBody origin=this.m_Body;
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
            var finalSnapshot=surface.MeshDiagnostic(this.m_Body);
            this.m_Report.landingMeshIdentity=finalSnapshot!=null?finalSnapshot.Identity:"";this.m_Report.landingMeshGeneration=finalSnapshot!=null?finalSnapshot.Generation:0;
            this.m_Report.landingMeshHit=surface.SampleMesh(this.m_Body,director.BodyToWorld(this.m_Body).Transposed*offset,out this.m_Report.landingMeshRadius).ToString();this.m_Report.landingFailure=director.LandingFailure??"";
            this.m_Report.landingEnded=finalSnapshot!=null&&finalSnapshot.Identity==this.m_ExpectedIdentity&&finalSnapshot.Generation==this.m_ExpectedGeneration&&altitude<surface.EyeHeightMeters+3&&altitude>surface.EyeHeightMeters-0.5&&surface.NavigationReady&&string.IsNullOrEmpty(director.LandingFailure)&&this.m_Report.landingMeshHit=="Hit";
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
        private static float ProjectionNear(Camera camera){var p=camera.projectionMatrix;float d=p.m22-1f;return Math.Abs(d)>1e-12f?p.m23/d:float.NaN;}
        private static bool Near(float a,float b,float tolerance)=>float.IsFinite(a)&&float.IsFinite(b)&&Math.Abs(a-b)<=tolerance;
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
            var radial=camera.GetComponent<Omni.RadialCamera>();
            float originalNear=camera.nearClipPlane,originalLog=radial!=null?radial.EffectiveLog2ViewScale:float.NaN;
            Omni.Logical.Scalar originalLogical=radial!=null?(Omni.Logical.Scalar)radial.nearClip:default;
            bool diagnostic=this.m_DiagnosticNear>0;summary.nearDiagnostic=diagnostic;summary.nearOriginal=originalNear;summary.nearRequested=this.m_DiagnosticNear;
            int phase=0;bool nearTouched=false;
            try{
                if(!on.Create()||!off.Create()){summary.captureFailure="render texture creation failed";yield break;}
                summary.captureOnId=on.GetEntityId().ToString();summary.captureOffId=off.GetEntityId().ToString();
                void OnRendered(UnityEngine.Rendering.ScriptableRenderContext context,Camera rendered){
                    if(rendered!=camera)return;
                    if(rendered.targetTexture==on&&phase==1){summary.nearBaselineCallback=camera.nearClipPlane;summary.projectionNearBaseline=ProjectionNear(camera);summary.logScaleBaseline=radial.EffectiveLog2ViewScale;summary.curveBaseline=Shader.GetGlobalVector("_OmniRadialCamera_Curve");summary.stateBaseline=Shader.GetGlobalVector("_OmniRadialCamera_State");}
                    else if(rendered.targetTexture==on){if(diagnostic){summary.nearOnCallback=camera.nearClipPlane;summary.projectionNearOn=ProjectionNear(camera);summary.logScaleOn=radial.EffectiveLog2ViewScale;summary.curveOn=Shader.GetGlobalVector("_OmniRadialCamera_Curve");summary.stateOn=Shader.GetGlobalVector("_OmniRadialCamera_State");}summary.brgGenerationOn=Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration;summary.brgModeOn=Omni.BatchRendering.RadialBatchRendererRegistry.Mode.ToString();observedRender(Time.frameCount);}
                    else if(rendered.targetTexture==off){if(diagnostic){summary.nearOffCallback=camera.nearClipPlane;summary.projectionNearOff=ProjectionNear(camera);summary.logScaleOff=radial.EffectiveLog2ViewScale;summary.curveOff=Shader.GetGlobalVector("_OmniRadialCamera_Curve");summary.stateOff=Shader.GetGlobalVector("_OmniRadialCamera_State");}summary.brgGenerationOff=Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration;summary.brgModeOff=Omni.BatchRendering.RadialBatchRendererRegistry.Mode.ToString();summary.offRenderFrame=Time.frameCount;summary.offCallbacks++;}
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
                    if(diagnostic){
                        if(radial==null||!radial.isActiveAndEnabled||!Near(originalNear,.3f,1e-5f)||!float.IsFinite(originalLog)){summary.captureFailure="diagnostic baseline near or Radial unavailable";yield break;}
                        phase=1;camera.cullingMask=oldMask|(1<<layer);camera.targetTexture=on;camera.Render();
                        camera.nearClipPlane=this.m_DiagnosticNear;nearTouched=true;radial.SetViewScale(Mathf.Pow(2f,originalLog));phase=2;
                    }
                    camera.cullingMask=oldMask|(1<<layer);camera.targetTexture=on;beforeRender();camera.Render();
                    camera.cullingMask=oldMask&~(1<<layer);camera.targetTexture=off;camera.Render();
                    summary.brgCaptureSameGeneration=summary.brgGenerationOn>=0&&summary.brgGenerationOn==summary.brgGenerationOff&&summary.brgGenerationOff==Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration&&summary.brgModeOn==summary.brgModeBefore&&summary.brgModeOff==summary.brgModeBefore;
                }finally{
                    UnityEngine.Rendering.RenderPipelineManager.endCameraRendering-=OnRendered;
                    if(nearTouched){camera.nearClipPlane=originalNear;radial.nearClip=originalLogical;}
                    if(diagnostic){
                        summary.diagnosticRestored=Near(camera.nearClipPlane,originalNear,1e-7f)&&radial!=null&&((Omni.Logical.Scalar)radial.nearClip).Equals(originalLogical)&&Near(radial.EffectiveLog2ViewScale,originalLog,1e-4f);
                        summary.diagnosticMappingSame=Near(summary.nearBaselineCallback,originalNear,1e-5f)&&Near(summary.nearOnCallback,this.m_DiagnosticNear,1e-6f)&&Near(summary.nearOffCallback,this.m_DiagnosticNear,1e-6f)&&
                            Near(summary.projectionNearOn,this.m_DiagnosticNear,1e-4f)&&Near(summary.projectionNearOff,this.m_DiagnosticNear,1e-4f)&&Near(summary.logScaleBaseline,originalLog,1e-4f)&&Near(summary.logScaleOn,originalLog,1e-4f)&&Near(summary.logScaleOff,originalLog,1e-4f)&&
                            summary.stateBaseline.x>0.5f&&Near(summary.curveBaseline.x,1f,1e-5f)&&Near(summary.curveBaseline.y,0f,1e-5f)&&(summary.stateBaseline-summary.stateOn).sqrMagnitude<1e-8f&&(summary.stateBaseline-summary.stateOff).sqrMagnitude<1e-8f&&Near(summary.curveBaseline.w,originalLog,1e-4f)&&
                            (summary.curveBaseline-summary.curveOn).sqrMagnitude<1e-8f&&(summary.curveBaseline-summary.curveOff).sqrMagnitude<1e-8f;
                    }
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
