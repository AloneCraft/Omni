using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.Earth.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Earth2.Editor{
    /// <summary>
    /// Earth2.unity を Edit Mode で開き、決めた姿勢ごとにカメラの画像を撮る(Tools/Invoke-OmniOpenEditorCommand.ps1 の capture-earth2)。今の EarthCapture の流れを手本にした。
    /// 引数: 出力フォルダー | 姿勢 "名前=緯度,経度,高度km,向き,俯角;..." | 太陽 "緯度,経度"(省くと場面のまま) | 選択 "mode=normal|tiles|gaps;size=1280x720"。
    /// mode=tiles は区画の色分け、mode=gaps は地表を真っ白・背景を黒・空と後処理を止めて描き、球に当たるはずの画素のうち黒い画素(すき間)を数える。
    /// 結果: &lt;フォルダー&gt;/&lt;名前&gt;.png と report.txt(最後の行が exit=0 なら全部撮れた、1 は失敗)。終わったら前に開いていた場面を開き直す。
    /// </summary>
    public static class Earth2Capture{
        private struct Pose{public string Name;public double Latitude,Longitude,AltitudeMeters,Heading,Pitch;}

        private const double MinimumPoseSeconds=2.5,StartTimeoutSeconds=60;
        private const int MinimumTicks=12;
        private const string ActiveKey="Earth2Capture.Active",OutputKey="Earth2Capture.Output",PosesKey="Earth2Capture.Poses",SunKey="Earth2Capture.Sun",
            OptionsKey="Earth2Capture.Options",IndexKey="Earth2Capture.Index",ReopenKey="Earth2Capture.Reopen";

        private static readonly List<Pose> poses=new List<Pose>();
        private static readonly StringBuilder report=new StringBuilder();
        private static string output,mode="normal";
        private static Earth2WeatherPreset weatherPreset=Earth2WeatherPreset.Clear;
        private static bool sunAuto;
        private static Omni.Earth.EarthCloudMode? cloudMode;
        private static int width=1280,height=720,index,ticks;
        private static double poseStart,runStart;
        private static bool started,needNext;
        private static Earth2Surface surface;
        private static EarthOrbitCamera orbit;
        private static Camera camera;
        private static RenderTexture target;
        private static int failures;

        /// <summary>開いている Editor で撮り始める。保存していない場面があるとき・Play 中・前の撮影が終わっていないときは始めない。</summary>
        public static string StartInEditor(string outputFolder,string posesText,string sunText,string optionsText){
            if(SessionState.GetBool(ActiveKey,false)){throw new InvalidOperationException("前の撮影が終わっていません。");}
            if(EditorApplication.isPlayingOrWillChangePlaymode){throw new InvalidOperationException("Play 中は始めません。");}
            if(string.IsNullOrEmpty(outputFolder)){throw new ArgumentException("出力フォルダーがありません。");}
            var previous=new List<string>();
            for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++){
                var scene=UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if(scene.isDirty){throw new InvalidOperationException("保存していない場面があるので始めません: "+scene.path);}
                if(!string.IsNullOrEmpty(scene.path)){previous.Add(scene.path);}
            }
            Directory.CreateDirectory(outputFolder);
            if(File.Exists(Path.Combine(outputFolder,"report.txt"))){File.Delete(Path.Combine(outputFolder,"report.txt"));}
            SessionState.SetString(OutputKey,outputFolder);
            SessionState.SetString(PosesKey,posesText??"");
            SessionState.SetString(SunKey,sunText??"");
            SessionState.SetString(OptionsKey,optionsText??"");
            SessionState.SetInt(IndexKey,-1);
            SessionState.SetString(ReopenKey,string.Join("|",previous));
            SessionState.SetBool(ActiveKey,true);
            Resume();
            return "started "+outputFolder+" (reopen after: "+string.Join(",",previous)+")";
        }

        // スクリプトの読み直しで static の状態は消えるので、依頼は SessionState に置き、読み直しの後に続ける。
        [InitializeOnLoadMethod]
        private static void Resume(){
            if(!SessionState.GetBool(ActiveKey,false)){return;}
            try{
                output=SessionState.GetString(OutputKey,"");
                ParseOptions(SessionState.GetString(OptionsKey,""));
                ParsePoses(SessionState.GetString(PosesKey,""));
                index=Math.Max(-1,SessionState.GetInt(IndexKey,-1)-1);
                needNext=true;started=false;surface=null;orbit=null;camera=null;target=null;failures=0;
                runStart=EditorApplication.timeSinceStartup;
                EditorApplication.update-=Tick;
                EditorApplication.update+=Tick;
            }catch(Exception error){
                Debug.LogException(error);
                report.Append("ERROR ").Append(error.Message).Append('\n');
                Finish(1);
            }
        }

        private static void ParseOptions(string text){
            mode="normal";width=1280;height=720;weatherPreset=Earth2WeatherPreset.Clear;sunAuto=false;cloudMode=null;
            if(string.IsNullOrWhiteSpace(text)){return;}
            foreach(string item in text.Split(';')){
                string[] pair=item.Split('=');
                if(pair.Length!=2){continue;}
                string key=pair[0].Trim(),value=pair[1].Trim();
                if(key=="clouds"){
                    if(!Enum.TryParse(value,true,out Omni.Earth.EarthCloudMode parsed)){throw new ArgumentException("clouds は None / Shell / Volume / Auto です: "+value);}
                    cloudMode=parsed;
                }else if(key=="sun"){
                    if(value!="auto"){throw new ArgumentException("sun は auto です(太陽の緯度・経度は 3 つ目の引数): "+value);}
                    sunAuto=true;
                }else if(key=="weather"){
                    if(!Enum.TryParse(value,true,out weatherPreset)){throw new ArgumentException("weather は Clear / Hazy / Overcast / Fog / Sunset / MorningMist です: "+value);}
                }else if(key=="mode"){
                    if(value!="normal"&&value!="tiles"&&value!="gaps"){throw new ArgumentException("mode は normal / tiles / gaps です: "+value);}
                    mode=value;
                }else if(key=="size"){
                    string[] parts=value.Split('x');
                    if(parts.Length!=2||!int.TryParse(parts[0],out width)||!int.TryParse(parts[1],out height)){throw new ArgumentException("size は 1280x720 の形です: "+value);}
                }else{throw new ArgumentException("知らない選択: "+key);}
            }
        }

        private static void ParsePoses(string text){
            poses.Clear();
            if(string.IsNullOrWhiteSpace(text)){
                text="space=22,80,20000,10,-90;orbit=27,81,400,10,-40;high=30,81.3,40,10,-15;mid=30.6,81.3,5,15,-10;low=31,81.42,0.3,0,-6;ground=31.18,81.5,0.002,-124,3";
            }
            foreach(string item in text.Split(';')){
                if(string.IsNullOrWhiteSpace(item)){continue;}
                string[] pair=item.Split('=');
                if(pair.Length!=2){throw new ArgumentException("姿勢は 名前=緯度,経度,高度km,向き,俯角 の形です: "+item);}
                double[] v=Numbers(pair[1],5);
                poses.Add(new Pose{Name=pair[0].Trim(),Latitude=v[0],Longitude=v[1],AltitudeMeters=v[2]*1000.0,Heading=v[3],Pitch=v[4]});
            }
        }

        private static double[] Numbers(string text,int count){
            string[] parts=text.Split(',');
            if(parts.Length!=count){throw new ArgumentException(count+" 個の数が要ります: "+text);}
            var values=new double[count];
            for(int i=0;i<count;i++){
                if(!double.TryParse(parts[i],NumberStyles.Float,CultureInfo.InvariantCulture,out values[i])){throw new ArgumentException("数値として読めません: "+parts[i]);}
            }
            return values;
        }

        private static void Begin(){
            if(EditorSceneManager.GetActiveScene().path!=Earth2SceneBuilder.ScenePath){EditorSceneManager.OpenScene(Earth2SceneBuilder.ScenePath,OpenSceneMode.Single);}
            surface=UnityEngine.Object.FindAnyObjectByType<Earth2Surface>();
            orbit=UnityEngine.Object.FindAnyObjectByType<EarthOrbitCamera>();
            if(surface==null||orbit==null||!orbit.TryGetComponent(out camera)){throw new InvalidOperationException("Earth2.unity に地表かカメラの部品がありません。build-earth2-scene を実行してください。");}
            string sun=SessionState.GetString(SunKey,"");
            if(!string.IsNullOrEmpty(sun)){
                double[] v=Numbers(sun,2);
                Light light=RenderSettings.sun;
                if(light==null){throw new InvalidOperationException("太陽の Light がありません。");}
                Omni.Earth.Editor.EarthSceneBuilder.SetSunDirection(light,v[0],v[1]);
            }
            var weather=UnityEngine.Object.FindAnyObjectByType<Earth2Weather>();
            if(weather!=null){weather.Preset=weatherPreset;}
            if(cloudMode.HasValue){
                var skyForClouds=UnityEngine.Object.FindAnyObjectByType<Omni.Earth.EarthSkyRenderer>();
                if(skyForClouds!=null){skyForClouds.CloudMode=cloudMode.Value;}
            }
            if(mode=="gaps"){
                // すき間を数える描き方: 地表は真っ白、背景は黒。空・雲・自動露出・後処理・画面のぼかしは止める(すき間の黒い画素を埋めたり明るさを変えたりしないように)。
                surface.DebugView=Earth2DebugView.Solid;
                var sky=surface.GetComponent<Omni.Earth.EarthSkyRenderer>();
                if(sky!=null){sky.enabled=false;}
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
                var data=camera.GetUniversalAdditionalCameraData();
                data.renderPostProcessing=false;data.antialiasing=AntialiasingMode.None;
            }else if(mode=="tiles"){
                surface.DebugView=Earth2DebugView.Tiles;
            }else{
                surface.DebugView=Earth2DebugView.None;
            }
            report.Append("mode=").Append(mode).Append(" size=").Append(width).Append('x').Append(height)
                .Append(" split=").Append(F(surface.SplitDistance)).Append(" maxLevel=").Append(surface.MaxLevel).Append('\n');
            Flush();
            started=true;
        }

        private static void Tick(){
            try{
                if(EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
                double now=EditorApplication.timeSinceStartup;
                if(!started){
                    if(now-runStart>StartTimeoutSeconds){throw new TimeoutException("始められません。");}
                    Begin();return;
                }
                if(target==null){target=new RenderTexture(width,height,24,RenderTextureFormat.ARGBHalf){name="Earth2Capture"};}
                if(needNext){needNext=false;Next(now);return;}
                EditorApplication.QueuePlayerLoopUpdate();
                // 降水の時間を進め、カメラの足元へ置き直す(編集中の画面では LateUpdate が毎フレームは呼ばれない)。
                var precipitationTick=UnityEngine.Object.FindAnyObjectByType<Earth2Precipitation>();
                if(precipitationTick!=null){
                    precipitationTick.Refresh(0.05f);
                    // 編集中は VFX の時間が進まないので、検証の VFX(VfxComparisonInitialState)と同じく、手で進める。
                    var rainEffect=precipitationTick.Effect;
                    if(rainEffect!=null&&rainEffect.enabled&&!Application.isPlaying){
                        if(ticks==0){rainEffect.resetSeedOnPlay=false;rainEffect.startSeed=48u;rainEffect.Reinit();}
                        rainEffect.Simulate(1f/60f,2u);
                    }
                }
                UnityEngine.Object.FindAnyObjectByType<Earth2Storm>()?.UpdateVeil(0.05f);
                Render();
                ticks++;
                if(ticks<MinimumTicks||now-poseStart<MinimumPoseSeconds){return;}
                Pose pose=poses[index];
                // 名前が scene- で始まる姿勢は、Scene View も撮る(Game View と Scene View で同じに描けるかを見る。今の EarthCapture と同じ合わせ方)。
                bool scenePose=pose.Name.StartsWith("scene-",StringComparison.Ordinal);
                if(scenePose&&sceneViewStage==0){sceneViewStage=BeginSceneViewSync();sceneViewTicks=0;if(sceneViewStage==1){return;}}
                if(sceneViewStage==1){sceneViewTicks++;sceneView?.Repaint();if(sceneViewTicks<SceneViewSyncTicks){return;}}
                Render();
                Earth2SelectionStats stats=surface.LastStats;
                string gapState=mode=="gaps"?CountGaps(pose):null;
                Save(pose.Name);
                string sceneState=scenePose?SaveSceneView(pose.Name+"-sceneview"):null;
                sceneViewStage=0;
                var sky=surface.GetComponent<Omni.Earth.EarthSkyRenderer>();
                report.Append(pose.Name)
                    .Append(" latitude=").Append(F(pose.Latitude)).Append(" longitude=").Append(F(pose.Longitude)).Append(" altitudeKm=").Append(F(pose.AltitudeMeters/1000.0))
                    .Append(" heading=").Append(F(pose.Heading)).Append(" pitch=").Append(F(pose.Pitch))
                    .Append(" tiles=").Append(stats.Selected).Append(" deepest=").Append(stats.DeepestLevel).Append(" visited=").Append(stats.Visited)
                    .Append(" frustumCulled=").Append(stats.FrustumCulled).Append(" horizonCulled=").Append(stats.HorizonCulled).Append(" overflow=").Append(stats.Overflow)
                    .Append(" prepareMs=").Append(F(surface.LastPrepareMilliseconds)).Append(" referenceM=").Append(F(surface.LastReferenceHeight)).Append(" groundM=").Append(F(orbit.GroundMeters)).Append(" failure=").Append(surface.LastFailure??"-")
                    .Append(" sky=").Append(sky==null?"none":!sky.enabled?"off":sky.Status??"ok")
                    .Append(" weather=").Append(weatherPreset).Append("/cloudDensity=").Append(sky==null?"-":F(sky.CloudDensity)).Append("/groundHaze=").Append(sky==null?"-":F(sky.GroundHazePerKm))
                    // 太陽の高度角(見ている場所の鉛直から。90 度が真上)と向き。天候の太陽が効いているかを見る。
                    .Append("/sunElevation=").Append(F(SunElevationDegrees()))
                    .Append("/rain=").Append(RainState())
                    // 地形の地域の癖(尾根の強さ / 振れ幅の倍率 / 追加の指数)。
                    .Append("/character=").Append(CharacterState(pose.Latitude,pose.Longitude))
                    // シェーダーへ届いた雲の値(x: 雲の描き方、y: 濃さ、z: 立体の重み、w: 雲の量の加算)
                    .Append("/cloudParams=").Append(Shader.GetGlobalVector("_EarthCloudParams").ToString("F2"))
                    .Append(gapState!=null?" "+gapState:"").Append(sceneState!=null?" "+sceneState:"").Append('\n');
                Flush();
                Next(now);
            }catch(Exception error){
                Debug.LogException(error);
                report.Append("ERROR ").Append(error.Message).Append('\n');
                Finish(1);
            }
        }

        private static void Next(double now){
            index++;
            SessionState.SetInt(IndexKey,index+1);
            if(index>=poses.Count){Finish(failures>0?1:0);return;}
            Pose pose=poses[index];
            // sun=auto: 太陽を、見る場所の昼側(場所の緯度・経度に対し、東へ 40 度、緯度は同じ)に置く。夜側の場所でも地表を見られるように。
            if(sunAuto){
                Light light=RenderSettings.sun;
                if(light!=null){Omni.Earth.Editor.EarthSceneBuilder.SetSunDirection(light,pose.Latitude*0.7,pose.Longitude+40.0);}
            }
            orbit.SetPose(pose.Latitude,pose.Longitude,pose.AltitudeMeters,pose.Heading,pose.Pitch);
            // 天候の太陽の高度角は、カメラの足元から見た角度なので、姿勢を決めた後に当て直す。
            var weatherAfter=UnityEngine.Object.FindAnyObjectByType<Earth2Weather>();
            if(weatherAfter!=null){weatherAfter.Refit();}
            var precipitationAfter=UnityEngine.Object.FindAnyObjectByType<Earth2Precipitation>();
            if(precipitationAfter!=null){precipitationAfter.Refresh(0f);}
            ticks=0;poseStart=now;
        }

        /// <summary>
        /// 球に当たるはずの画素のうち、白くない画素(すき間)を数える。画素ごとに目からの向きで球(高さ 0)との交わりを解く。
        /// 球の縁のごく近く(粗い区画の平らな三角形が球の内側へ入る分 = 高度 ÷ 倍率² と 1 m の大きいほう)は数えない。
        /// Game View(目が Radial の中心)では Radial は距離だけを写し向きを変えないので、この判定がそのまま使える。
        /// </summary>
        private static string CountGaps(Pose pose){
            var image=new Texture2D(width,height,TextureFormat.RGBAHalf,false,true);
            RenderTexture previous=RenderTexture.active;
            Color[] pixels;
            try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();pixels=image.GetPixels();}
            finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(image);}
            double radius=surface.Radius;
            EarthOrbitCamera.ViewVectors(orbit.LatitudeDegrees,orbit.LongitudeDegrees,orbit.HeadingDegrees,orbit.PitchDegrees,out EarthOrbitCamera.Vector3d outward,out _,out _);
            double eyeRadius=radius+orbit.HeightAboveSeaMeters;
            double ex=outward.X*eyeRadius,ey=outward.Y*eyeRadius,ez=outward.Z*eyeRadius;
            double split=surface.SplitDistance;
            double margin=Math.Max(1.0,orbit.HeightAboveSeaMeters/(split*split));
            double inner=radius-margin;
            Quaternion rotation=camera.transform.rotation;
            double tanY=Math.Tan(camera.fieldOfView*0.5*Math.PI/180.0),tanX=tanY*width/height;
            int expected=0,gaps=0,white=0;
            var gapSamples=new StringBuilder();
            for(int y=0;y<height;y++){
                for(int x=0;x<width;x++){
                    Color c=pixels[y*width+x];
                    bool lit=c.r>0.5f&&c.g>0.5f&&c.b>0.5f;
                    if(lit){white++;}
                    Vector3 local=new Vector3((float)(((x+0.5)/width*2-1)*tanX),(float)(((y+0.5)/height*2-1)*tanY),1f);
                    Vector3 d=(rotation*local).normalized;
                    double along=ex*d.x+ey*d.y+ez*d.z;
                    if(along>=0){continue;}
                    double cx=ex-along*d.x,cy=ey-along*d.y,cz=ez-along*d.z;
                    double closest=Math.Sqrt(cx*cx+cy*cy+cz*cz);
                    if(closest>=inner){continue;}
                    expected++;
                    if(!lit){
                        gaps++;
                        if(gaps<=8){gapSamples.Append(gapSamples.Length>0?",":"").Append(x).Append(':').Append(y);}
                    }
                }
            }
            if(expected==0||white==0){failures++;}
            if(gaps>0){failures++;}
            return "gaps="+gaps+" expected="+expected+" white="+white+" marginM="+F(margin)+(gaps>0?" gapPixels="+gapSamples:"");
        }

        // Scene View の合わせ方の段(0: まだ、1: 合わせを頼んで待っている、2: 合わせられない)と、待ったフレームの数
        private static int sceneViewStage,sceneViewTicks;
        private const int SceneViewSyncTicks=30;
        private static SceneView sceneView;
        private static bool sceneViewOpened;
        private static string sceneViewFailure;

        // Scene View の設定元を RadialCamera にし、位置・向き・画角の合わせを頼む(OmniSceneViewVerification の自動化の入口。Scene View の Unity の位置を
        // 合わせるだけでは、Omni の精密な位置(Logical)が同じにならない)。窓が無ければ撮る間だけ開く。頼めれば 1、できなければ 2。
        private static int BeginSceneViewSync(){
            sceneViewFailure=null;sceneViewOpened=false;
            sceneView=SceneView.lastActiveSceneView;
            if(sceneView==null&&SceneView.sceneViews.Count>0){sceneView=SceneView.sceneViews[0] as SceneView;}
            if(sceneView==null){sceneView=EditorWindow.CreateWindow<SceneView>();sceneViewOpened=sceneView!=null;}
            if(sceneView==null){sceneViewFailure="no-sceneview";return 2;}
            try{
                Omni.Editor.Diagnostics.OmniSceneViewVerification.ConfigureRadialModeForVerification(true);
                Omni.Editor.Diagnostics.OmniSceneViewVerification.RequestViewSyncToRadialSourceForVerification();
            }catch(Exception error){sceneViewFailure=error.Message.Replace(' ','_');return 2;}
            return 1;
        }

        // 合わせた後の Scene View のカメラで描き、画像にする。
        private static string SaveSceneView(string name){
            try{
                if(sceneViewStage!=1||sceneView==null||sceneView.camera==null){return "sceneview=failed("+(sceneViewFailure??"none")+")";}
                Camera sceneCamera=sceneView.camera;
                RenderTexture previous=sceneCamera.targetTexture;
                try{sceneCamera.targetTexture=target;sceneCamera.Render();}
                finally{sceneCamera.targetTexture=previous;}
                string tiles="sceneTiles="+surface.LastStats.Selected+"/camera="+(surface.LastCamera??"-")+"/failure="+(surface.LastFailure??"-").Replace(' ','_');
                Save(name);
                return "sceneview=saved "+tiles;
            }finally{
                if(sceneViewOpened&&sceneView!=null){sceneView.Close();}
                sceneView=null;sceneViewOpened=false;
            }
        }

        // 太陽の高度角(度)。カメラの足元の鉛直(天体の中心から見た向き)に対する、太陽の向きの高さ。
        private static double SunElevationDegrees(){
            Light light=RenderSettings.sun;
            if(light==null||camera==null){return double.NaN;}
            Omni.Earth.EarthDefinition.Direction(orbit.LatitudeDegrees,orbit.LongitudeDegrees,out double ux,out double uy,out double uz);
            Vector3 up=surface.transform.rotation*new Vector3((float)ux,(float)uy,(float)uz);
            Vector3 toSun=-light.transform.forward;
            return Math.Asin(Math.Clamp(Vector3.Dot(up,toSun),-1.0f,1.0f))*180.0/Math.PI;
        }

        private static void Render(){
            RenderTexture previous=camera.targetTexture;
            try{camera.targetTexture=target;camera.Render();}
            finally{camera.targetTexture=previous;}
        }

        private static void Save(string name){
            var image=new Texture2D(width,height,TextureFormat.RGB24,false);
            var ldr=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            RenderTexture previous=RenderTexture.active;
            try{
                Graphics.Blit(target,ldr);
                RenderTexture.active=ldr;image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();
                File.WriteAllBytes(Path.Combine(output,name+".png"),image.EncodeToPNG());
            }finally{
                RenderTexture.active=previous;RenderTexture.ReleaseTemporary(ldr);UnityEngine.Object.DestroyImmediate(image);
            }
        }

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
                Reopen();
            }
        }

        // 前に開いていた場面を開き直す(撮るために変えた値は保存しないので捨てられる)。
        private static void Reopen(){
            string text=SessionState.GetString(ReopenKey,"");
            SessionState.SetString(ReopenKey,"");
            if(string.IsNullOrEmpty(text)){return;}
            string[] paths=text.Split('|');
            for(int i=0;i<paths.Length;i++){EditorSceneManager.OpenScene(paths[i],i==0?OpenSceneMode.Single:OpenSceneMode.Additive);}
        }

        private static string CharacterState(double latitude,double longitude){
            double la=latitude*System.Math.PI/180.0,lo=longitude*System.Math.PI/180.0;
            var up=new Unity.Mathematics.double3(System.Math.Cos(la)*System.Math.Cos(lo),System.Math.Sin(la),System.Math.Cos(la)*System.Math.Sin(lo));
            Earth2HeightModel.Character(up,out double ridge,out double amplitude,out double hurst);
            return F(ridge)+"/"+F(amplitude)+"/"+F(hurst);
        }

        // 雨の VFX の状態(有効か・生きている粒子の数・ホストの位置)。雨が写らない時の切り分けに使う。
        private static string RainState(){
            var precipitation=UnityEngine.Object.FindAnyObjectByType<Earth2Precipitation>();
            if(precipitation==null){return "none";}
            var effect=precipitation.Effect;
            if(effect==null){return "noEffect";}
            return "intensity="+F(precipitation.Intensity)+",enabled="+effect.enabled+",alive="+effect.aliveParticleCount+",culled="+effect.culled+",cameraPos="+(Camera.main!=null?Camera.main.transform.position.ToString("F1"):"-")+",bounds="+(effect.GetComponent<Renderer>()!=null?effect.GetComponent<Renderer>().bounds.ToString("F0"):"-")+",hostLogical="+(effect.GetComponent<Omni.Logical.Transform>()!=null?effect.GetComponent<Omni.Logical.Transform>().LocalPosition.ToString():"-")+",paused="+effect.pause+",rendererEnabled="+(effect.GetComponent<Renderer>()!=null&&effect.GetComponent<Renderer>().enabled)+",pos="+effect.transform.position.ToString("F1");
        }

        private static string F(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);
    }
}
