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
    /// 着陸が地面から目の高さで終わること、エラーログが無いこと。Editor の batch 確認（SolarSystemSurfacePlayCheck）と同じ段階・同じ判定。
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

        [Serializable]
        public sealed class StepSummary{
            public string name="";
            public double requestedAltitude;
            public double groundAltitudeMeters;
            public string state="";
            public string body="";
            public int drawnCells,notReadyCells,pendingCells,builtCells,poolUsed,poolCapacity,starvedRequests;
            public double litPercent,brightPercent,magentaPercent;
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
            public bool landingBegun,landingEnded;
            public double landingFinalGroundAltitudeMeters,landingWallSeconds;
            public List<string> errors=new List<string>();
            public bool completed;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch(){
            if(Application.isEditor){return;}
            if(string.IsNullOrEmpty(ReadOption("solar-surface-acceptance"))){return;}
            var host=new GameObject("SolarSurfacePlayerAcceptance");
            DontDestroyOnLoad(host);
            var acceptance=host.AddComponent<SolarSurfacePlayerAcceptance>();
            acceptance.m_Output=ReadOption("solar-output");
            string body=ReadOption("solar-surface-body");
            if(!string.IsNullOrEmpty(body)){
                if(!Enum.TryParse(body,true,out SolarBody parsed)){Debug.LogError(LogPrefix+"天体名が分かりません: "+body);Application.Quit(2);return;}
                acceptance.m_Body=parsed;
            }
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
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            Debug.Log(LogPrefix+"開始します。天体="+this.m_Body+" 描画API="+this.m_Report.graphicsDeviceType+" 品質="+this.m_Report.qualityLevel);

            SolarSystemDirector director=null;SolarSurfaceController surface=null;SolarSystemShading shading=null;
            for(int i=0;i<900&&(director==null||!director.Started||surface==null||shading==null);i++){
                director=FindAnyObjectByType<SolarSystemDirector>();surface=FindAnyObjectByType<SolarSurfaceController>();shading=FindAnyObjectByType<SolarSystemShading>();
                yield return null;
            }
            if(director==null||!director.Started||surface==null||shading==null){this.Fail("Director・地表の切替役・照明が揃いません。");}
            else{
                director.InputSuppressed=true;
                director.SetEpoch(Epoch);
                director.Clock.SetPaused(true);
                this.m_Report.screenWidth=Screen.width;this.m_Report.screenHeight=Screen.height;
                for(int step=0;step<Steps.Length;step++){
                    yield return this.RunStep(director,surface,shading,step);
                    if(this.m_Report.errors.Count>0&&this.m_Report.steps.Count>0&&this.m_Report.steps[this.m_Report.steps.Count-1].timedOut){break;}
                }
                if(this.m_Report.errors.Count==0){yield return this.Landing(director,surface);}
            }
            if(surface!=null&&surface.Streaming!=null){this.m_Report.packLocation=surface.Streaming.Location;this.m_Report.packsOverHttp=surface.Streaming.IsHttp;}
            this.m_Report.completed=this.m_Report.errors.Count==0;
            Application.logMessageReceived-=this.OnLog;
            this.Publish("report.json",System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(this.m_Report,true)));
            this.Publish("complete.json",System.Text.Encoding.UTF8.GetBytes("{\"runId\":\""+runId+"\",\"completed\":"+(this.m_Report.completed?"true":"false")+"}"));
            Debug.Log(LogPrefix+"終了しました。成功="+this.m_Report.completed+" エラー="+this.m_Report.errors.Count+"件");
            if(Application.platform!=RuntimePlatform.WebGLPlayer){Application.Quit(this.m_Report.completed?0:1);}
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
            Color32[] pixels=null;
            int width=1280,height=720;
            yield return this.Render(director.RenderCamera,width,height,p=>pixels=p);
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
            SolarSystemCameraController camera=director.CameraController;
            Double3 offset=SolarSystemMath.Difference(camera.Position,director.Position(this.m_Body));
            summary.groundAltitudeMeters=camera.AltitudeAbove(this.m_Body,offset,director);
            summary.state=surface.State.ToString();summary.body=surface.ActiveBody?.ToString()??"-";
            PlanetHeightTerrainSource t=surface.Terrain;
            if(t!=null&&t.isActiveAndEnabled){
                summary.drawnCells=t.LastDrawnCells;summary.notReadyCells=t.LastNotReadyCells;summary.pendingCells=t.PendingGeneration;summary.builtCells=t.BuiltCells;
                summary.poolUsed=t.UsedSlots;summary.poolCapacity=t.PoolCapacity;summary.starvedRequests=t.StarvedRequests;
            }
            var reasons=new List<string>();
            if(summary.timedOut){reasons.Add("落ち着きません");}
            if(expectNear&&surface.State!=SolarSurfaceState.Near){reasons.Add("状態が Near ではありません("+surface.State+")");}
            if(expectNear&&summary.drawnCells<1){reasons.Add("描いた Cell が 0");}
            if(!expectNear&&surface.State==SolarSurfaceState.Near){reasons.Add("遠い段階で地形だけを描いています");}
            if(summary.magentaPercent>=0.5){reasons.Add("診断色が "+summary.magentaPercent.ToString("0.00",CultureInfo.InvariantCulture)+"%");}
            // 近い段階は画面の大半を地面が占める。遠い段階は月が小さい円板で、薄い軌道線や星の粒（品質で太さが変わる）が「描画」の割合を決めるので、月の円板そのもの（明るい画素）を見る。
            // 画面の大半を地面が占めるのは 1R より近い段階だけ。4R・2R では小さな天体(水星)の円板が画面の 8% ほどで、画質(WebGPU の Mobile)でも割合が変わる。
            if(expectNear&&step.Altitude>-1&&summary.litPercent<20){reasons.Add("描画が "+summary.litPercent.ToString("0.0",CultureInfo.InvariantCulture)+"% しかありません");}
            if(summary.brightPercent<0.3){reasons.Add(this.m_Body+" が描かれていません(明るい画素 "+summary.brightPercent.ToString("0.00",CultureInfo.InvariantCulture)+"%)");}
            if(!string.IsNullOrEmpty(surface.Failure)){reasons.Add("地表が無効です: "+surface.Failure);}
            summary.passed=reasons.Count==0;summary.note=string.Join(" / ",reasons);
            this.m_Report.steps.Add(summary);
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

        // 通常の画面（ポストエフェクトあり）を、半精度でなく 8 bit の RenderTexture へ撮り、非同期に読み戻す（WebGPU は同期の読み戻しに対応しない）。
        private IEnumerator Render(Camera camera,int width,int height,Action<Color32[]> done){
            var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default){name="SolarSurfaceAcceptance"};
            RenderTexture previous=camera.targetTexture;
            try{
                camera.targetTexture=target;
                try{camera.Render();}finally{camera.targetTexture=previous;}
                UnityEngine.Rendering.AsyncGPUReadbackRequest request=UnityEngine.Rendering.AsyncGPUReadback.Request(target,0,TextureFormat.RGBA32);
                double deadline=Time.realtimeSinceStartupAsDouble+30;
                while(!request.done){
                    if(Time.realtimeSinceStartupAsDouble>deadline){this.Fail("読み戻しが 30 秒で終わりません。");yield break;}
                    yield return null;
                }
                if(request.hasError){this.Fail("読み戻しに失敗しました。");yield break;}
                var raw=request.GetData<Color32>();
                // 読み戻しの並びは Texture2D と同じ（下の行から）なので、そのまま PNG にできる（SolarSystemPlayerAcceptance と同じ）。
                done(raw.ToArray());
            }finally{target.Release();Destroy(target);}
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
