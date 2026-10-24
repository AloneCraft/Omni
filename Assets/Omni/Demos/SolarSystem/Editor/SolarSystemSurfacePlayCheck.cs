using System;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// SolarSystem.unity を Play して、月の地表を軌道から地上 2 m まで段階ごとに撮る(batchmode の確認用)。
    /// 各段階で、地形の Cell の生成待ちと未準備が無くなるまで待ってから撮り、地表の状態(Far / Warm / Near)・描いた Cell・地面の高さ・画像の明るい画素の割合を記録する。
    /// 時刻は固定(時計を止める)。地点は太陽高度が約 35° の昼側(陰影が見える所)。
    /// 結果は TestResults/SolarSystem/surface-play/ の report.txt と step-*.png(-surfaceOut で変更)。
    /// 入口: -executeMethod Omni.SolarSystem.Editor.SolarSystemSurfacePlayCheck.RunCommandLine。終了コード 0 = 全段階を撮った、2 = 時間切れ、3 = 準備に失敗。
    /// </summary>
    public static class SolarSystemSurfacePlayCheck{
        private const string ActiveKey="SolarSystemSurfacePlayCheck.Active";
        private const string PlayRequestedKey="SolarSystemSurfacePlayCheck.PlayRequested";
        private const string RetryKey="SolarSystemSurfacePlayCheck.Retries";
        private const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        private const int Width=1280,Height=720;
        private const double StepTimeoutSeconds=60,TotalTimeoutSeconds=1200;
        private static readonly DateTime Epoch=new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc);

        // 高度: 正なら地面からのメートル、負なら赤道半径の倍数(−4 = 4R)。見下ろし角(度、90 = 真下)。
        private static readonly (string Name,double Altitude,double Pitch)[] Steps={
            ("far-12R",-12,90),("orbit-4R",-4,90),("orbit-2R",-2,90),("orbit-0.3R",-0.3,60),
            ("alt-50km",50000,30),("alt-5km",5000,20),("alt-500m",500,15),("alt-50m",50,12),("alt-5m",5,10),("ground-2m",2,8),
        };

        private static string OutputFolder=>Argument("-surfaceOut")??"TestResults/SolarSystem/surface-play";
        private static readonly StringBuilder s_Report=new StringBuilder();
        private static int s_Step;
        private static bool s_Started,s_Placed;
        private static int s_StableFrames;
        private static double s_StepStart,s_TotalStart,s_WaitingSince=-1;
        private static RenderTexture s_Target;
        private static SolarSystemDirector s_Director;
        private static SolarSurfaceController s_Surface;
        private static SolarSystemShading s_Shading;

        public static void RunCommandLine(){
            try{
                Directory.CreateDirectory(OutputFolder);
                foreach(string old in Directory.GetFiles(OutputFolder)){File.Delete(old);}
                SessionState.SetBool(ActiveKey,true);
                SessionState.SetBool(PlayRequestedKey,false);
                SessionState.SetInt(RetryKey,0);
                Resume();
            }catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
        }

        /// <summary>確かめる天体(-surfaceBody <名前>、既定は月)。</summary>
        private static SolarBody Body{
            get{
                string name=Argument("-surfaceBody");
                return string.IsNullOrEmpty(name)?SolarBody.Moon:(SolarBody)Enum.Parse(typeof(SolarBody),name,true);
            }
        }

        private static string Argument(string name){
            string[] arguments=Environment.GetCommandLineArgs();
            for(int i=0;i+1<arguments.Length;i++){if(arguments[i]==name){return arguments[i+1];}}
            return null;
        }

        [InitializeOnLoadMethod]
        private static void Resume(){
            if(!SessionState.GetBool(ActiveKey,false)){return;}
            EditorApplication.update-=Tick;EditorApplication.update+=Tick;
        }

        // 例外は 1 回で止める(毎フレーム同じ例外を出し続けてログが膨れないように)。
        private static void Tick(){
            try{
                Step();
            }catch(Exception error){
                Debug.LogException(error);
                Finish(3,"exception: "+error.GetType().Name+" "+error.Message);
            }
        }

        private static void Step(){
            if(!EditorApplication.isPlaying){
                if(EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
                if(!SessionState.GetBool(PlayRequestedKey,false)){
                    EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
                    SessionState.SetBool(PlayRequestedKey,true);
                    Debug.Log("[SurfacePlayCheck] scene opened; entering Play");
                    EditorApplication.isPlaying=true;
                }
                return;
            }
            if(!s_Started){
                if(s_WaitingSince<0){s_WaitingSince=EditorApplication.timeSinceStartup;}
                s_Director=UnityEngine.Object.FindFirstObjectByType<SolarSystemDirector>();
                s_Surface=UnityEngine.Object.FindFirstObjectByType<SolarSurfaceController>();
                s_Shading=UnityEngine.Object.FindFirstObjectByType<SolarSystemShading>();
                // Play に入るときにスクリプトが再コンパイルされると(ドメインの再読み込みを切った Play)、Director の暦・時計(保存されない値)が失われたまま
                // Started だけが残る。その状態なら Play を出て入り直す(2 回目は再コンパイルが起きない)。
                if(s_Director!=null&&s_Director.Started&&(s_Director.Simulation==null||s_Director.Clock==null)){
                    int retries=SessionState.GetInt(RetryKey,0);
                    if(retries>=2){Finish(3,"the director lost its state after a script reload while entering Play");return;}
                    SessionState.SetInt(RetryKey,retries+1);
                    Debug.Log("[SurfacePlayCheck] the director lost its state (script reload while entering Play); re-entering Play");
                    SessionState.SetBool(PlayRequestedKey,false);s_WaitingSince=-1;
                    EditorApplication.isPlaying=false;
                    return;
                }
                if(s_Director==null||!s_Director.Started||s_Surface==null||s_Shading==null){
                    if(EditorApplication.timeSinceStartup-s_WaitingSince>120){Finish(3,"the scene objects never became ready (director="+(s_Director!=null)+" surface="+(s_Surface!=null)+" shading="+(s_Shading!=null)+")");}
                    return;
                }
                s_Director.InputSuppressed=true;
                s_Director.SetEpoch(Epoch);
                s_Director.Clock.SetPaused(true);
                Camera camera=s_Director.RenderCamera;
                s_Target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32){name="SurfacePlayCheck"};
                camera.targetTexture=s_Target;
                s_Report.AppendLine("Solar surface play check  "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture));
                s_Report.AppendLine("graphics: "+SystemInfo.graphicsDeviceType+"  "+SystemInfo.graphicsDeviceName+"  epoch "+Epoch.ToString("O",CultureInfo.InvariantCulture));
                s_Started=true;s_TotalStart=EditorApplication.timeSinceStartup;s_Step=0;s_Placed=false;
                return;
            }
            if(EditorApplication.timeSinceStartup-s_TotalStart>TotalTimeoutSeconds){Finish(2,"total timeout");return;}
            if(s_Step>=Steps.Length){
                // 着陸の入口（BeginLanding）: 軌道の遠くから呼び、降りる途中と着いた後を撮る。
                if(!LandingStep()){return;}
                Finish(0,"done");return;
            }
            if(!s_Placed){
                Place(Steps[s_Step]);
                s_Placed=true;s_StableFrames=0;s_StepStart=EditorApplication.timeSinceStartup;
                return;
            }
            // 時計を止めているので天体は動かないが、地表の地面の高さが届くと最低高度が変わる。低い段階は毎フレーム置き直す。
            if(Steps[s_Step].Altitude>0){Place(Steps[s_Step]);}
            var terrain=s_Surface.Terrain;
            bool settled=true;
            if(s_Surface.State!=SolarSurfaceState.Far&&terrain!=null&&terrain.isActiveAndEnabled){
                settled=terrain.PendingGeneration==0&&terrain.LastNotReadyCells==0&&terrain.CellsInFlight==0;
            }
            // 10R より近い段階は地形だけを描く状態(Near)まで待つ。遠い段階(12R)はメッシュ球のまま。
            bool expectNear=Steps[s_Step].Altitude>-10;
            if(expectNear&&s_Surface.State!=SolarSurfaceState.Near){settled=false;}
            s_StableFrames=settled?s_StableFrames+1:0;
            double waited=EditorApplication.timeSinceStartup-s_StepStart;
            bool timeout=waited>StepTimeoutSeconds;
            if((s_StableFrames>=10&&waited>1.5)||timeout){
                Capture(Steps[s_Step],waited,timeout);
                s_Step++;s_Placed=false;
            }
        }

        // 着陸の確認の撮影時刻（着陸の進み。SolarSystemDirector.LandingElapsedSeconds）。地形が追いつくまで進みが遅くなるので、実時間ではなく進みで撮る。
        private static readonly double[] LandingTimes={3,8,14,SolarSystemDirector.LandingSeconds-0.05};
        private static bool s_LandingBegun;
        private static double s_LandingStartReal;
        private static int s_LandingIndex;

        // true = 着陸の確認が終わった。
        private static bool LandingStep(){
            double now=EditorApplication.timeSinceStartup;
            if(!s_LandingBegun){
                // 太陽の遠景から月へ飛び、着陸する（入口は HUD の「着陸」ボタンと同じ BeginLanding）。
                s_Director.CameraController.PlaceRelative(SolarBody.Earth,new Double3(0,0,-4*s_Director.Radius(SolarBody.Earth)),s_Director);
                if(!s_Director.CanLand(Body)){Finish(3,"the body cannot be landed on (no surface probe)");return false;}
                s_Director.BeginLanding(Body);
                s_LandingBegun=true;s_LandingStartReal=now;s_LandingIndex=0;
                s_Report.AppendLine();s_Report.AppendLine("[landing] BeginLanding("+Body+") from 4 radii; landing seconds="+SolarSystemDirector.LandingSeconds.ToString("0",CultureInfo.InvariantCulture));
                return false;
            }
            double elapsed=s_Director.LandingElapsedSeconds;
            if(now-s_LandingStartReal>StepTimeoutSeconds*4){Finish(2,"landing timeout (progress "+elapsed.ToString("0.0",CultureInfo.InvariantCulture)+" s)");return false;}
            if(s_LandingIndex<LandingTimes.Length&&elapsed>=LandingTimes[s_LandingIndex]){
                var name="landing-t"+LandingTimes[s_LandingIndex].ToString("0",CultureInfo.InvariantCulture);
                Capture((name,0,0),now-s_LandingStartReal,false);
                s_Step++;s_LandingIndex++;
            }
            if(s_LandingIndex>=LandingTimes.Length){
                // 最後の撮影は着陸の終わりの直前。着陸が終わる（Director が降下を外す）まで待ってから判定する。
                if(s_Director.LandingBody.HasValue){return false;}
                SolarSystemCameraController camera=s_Director.CameraController;
                Double3 offset=SolarSystemMath.Difference(camera.Position,s_Director.Position(Body));
                double altitude=camera.AltitudeAbove(Body,offset,s_Director);
                bool landed=!s_Director.LandingBody.HasValue&&altitude<s_Surface.EyeHeightMeters+3&&altitude>s_Surface.EyeHeightMeters-0.5;
                s_Report.AppendLine("[landing] final altitude(ground)="+altitude.ToString("0.###",CultureInfo.InvariantCulture)+" m  landed="+landed+"  state="+s_Surface.State);
                if(!landed){Finish(2,"the landing did not end at eye height on the ground");return false;}
                return true;
            }
            return false;
        }

        // 段階の姿勢: 太陽高度 約 35° の地点の真上(高い段階は天体の中心を見る、低い段階は地平線の少し下を見る)。
        private static void Place((string Name,double Altitude,double Pitch) step){
            SolarBody body=Body;
            Vector4 sun=s_Shading.Data.Sun[(int)body];
            Double3 sunLocal=new Double3(sun.x,sun.y,sun.z).Normalized;
            Double3 side=Double3.Cross(sunLocal,new Double3(0,1,0));
            if(side.Length<1e-6){side=new Double3(1,0,0);}
            side=side.Normalized;
            // 太陽の方向から 55° 傾けた地点(太陽高度 35°)。
            double tilt=55*Math.PI/180;
            Double3 up=(sunLocal*Math.Cos(tilt)+Double3.Cross(side,sunLocal).Normalized*Math.Sin(tilt)).Normalized;
            Double3 east=Double3.Cross(new Double3(0,1,0),up);
            if(east.Length<1e-6){east=new Double3(1,0,0);}
            east=east.Normalized;
            double pitch=step.Pitch*Math.PI/180;
            Double3 forward=(east*Math.Cos(pitch)-up*Math.Sin(pitch)).Normalized;
            Double3 cameraUp=(up*Math.Cos(pitch)+east*Math.Sin(pitch)).Normalized;
            double radius=s_Director.Radius(body);
            double altitude=step.Altitude>0?step.Altitude:-step.Altitude*radius;
            s_Director.CameraController.PlaceOnSurface(body,up,altitude,forward,cameraUp,s_Director);
        }

        private static void Capture((string Name,double Altitude,double Pitch) step,double waited,bool timeout){
            RenderTexture previous=RenderTexture.active;
            RenderTexture.active=s_Target;
            var texture=new Texture2D(Width,Height,TextureFormat.RGBA32,false);
            texture.ReadPixels(new Rect(0,0,Width,Height),0,0);texture.Apply();
            RenderTexture.active=previous;
            Color32[] pixels=texture.GetPixels32();
            int lit=0,magenta=0;double luminance=0;
            foreach(Color32 p in pixels){
                if(p.r>200&&p.b>200&&p.g<40){magenta++;continue;}
                int sum=p.r+p.g+p.b;
                if(sum>=24){lit++;luminance+=0.2126*p.r+0.7152*p.g+0.0722*p.b;}
            }
            string file=Path.Combine(OutputFolder,"step-"+s_Step.ToString("00",CultureInfo.InvariantCulture)+"-"+step.Name+".png");
            File.WriteAllBytes(file,texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            var terrain=s_Surface.Terrain;
            SolarSystemCameraController camera=s_Director.CameraController;
            Double3 offset=SolarSystemMath.Difference(camera.Position,s_Director.Position(Body));
            double altitude=camera.AltitudeAbove(Body,offset,s_Director);
            s_Report.AppendLine();
            s_Report.AppendLine("[step "+s_Step+"] "+step.Name+"  waited="+waited.ToString("0.0",CultureInfo.InvariantCulture)+" s"+(timeout?"  TIMEOUT":""));
            s_Report.AppendLine("  surface: state="+s_Surface.State+" body="+(s_Surface.ActiveBody?.ToString()??"-")+" failure="+(s_Surface.Failure??"none")+
                "  altitude(ground)="+altitude.ToString("0.###",CultureInfo.InvariantCulture)+" m  locked="+camera.BodyLocked);
            if(terrain!=null&&terrain.isActiveAndEnabled){
                s_Report.AppendLine("  terrain: drawn="+terrain.LastDrawnCells+" notReady="+terrain.LastNotReadyCells+" pending="+terrain.PendingGeneration+" inFlight="+terrain.CellsInFlight+
                    " built="+terrain.BuiltCells+" fromHeightSource="+terrain.CellsFromHeightSource+" failed="+terrain.FailedCells+" pool="+terrain.UsedSlots+"/"+terrain.PoolCapacity+
                    " starved="+terrain.StarvedRequests+" levels="+terrain.DescribeSelectedLevels());
            }
            s_Report.AppendLine("  image: lit="+(100.0*lit/pixels.Length).ToString("0.0",CultureInfo.InvariantCulture)+"%  magenta="+(100.0*magenta/pixels.Length).ToString("0.00",CultureInfo.InvariantCulture)+
                "%  meanLuminance(lit)="+(lit>0?luminance/lit:0).ToString("0.0",CultureInfo.InvariantCulture)+"  -> "+file);
            Debug.Log("[SurfacePlayCheck] step "+s_Step+" "+step.Name+" state="+s_Surface.State+" lit="+(100.0*lit/pixels.Length).ToString("0.0",CultureInfo.InvariantCulture)+"%");
        }

        private static void Finish(int code,string reason){
            s_Report.AppendLine();
            s_Report.AppendLine("result: "+reason+" (exit "+code+")");
            try{File.WriteAllText(Path.Combine(OutputFolder,"report.txt"),s_Report.ToString());}catch(Exception error){Debug.LogException(error);}
            Debug.Log("[SurfacePlayCheck] "+reason);
            if(s_Director!=null&&s_Director.RenderCamera!=null){s_Director.RenderCamera.targetTexture=null;}
            SessionState.SetBool(ActiveKey,false);
            EditorApplication.update-=Tick;
            EditorApplication.isPlaying=false;
            EditorApplication.Exit(code);
        }
    }
}
