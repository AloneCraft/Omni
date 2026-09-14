using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using L=Omni.Logical;

namespace Omni.EarthToMoon.Editor{
    /// <summary>Game Viewを実ペイン解像度で描画し、ConstantPixelSizeのHUDを縮小しないEditor専用レイアウトです。</summary>
    internal static class EarthToMoonGameViewLayout{
        private const int FreeAspectSizeIndex=0;
        internal static Vector2 CalculateWindowTarget(Vector2 viewPoints,float backingScale){
            if(viewPoints.x<=0||viewPoints.y<=0||!float.IsFinite(backingScale)||backingScale<=0){
                throw new ArgumentOutOfRangeException(nameof(viewPoints));
            }
            return new Vector2(Mathf.Round(viewPoints.x*backingScale),Mathf.Round(viewPoints.y*backingScale));
        }

        internal static int GetSelectedSizeIndex(EditorWindow gameView){
            if(gameView==null){throw new ArgumentNullException(nameof(gameView));}
            Type type=gameView.GetType();const BindingFlags instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
            PropertyInfo selected=type.GetProperty("selectedSizeIndex",instance);
            if(selected==null){throw new MissingMemberException("Unity 6000.5 Game ViewのselectedSizeIndexを解決できません。");}
            return (int)selected.GetValue(gameView);
        }

        internal static Vector2 UseWindowResolution(EditorWindow gameView){
            if(gameView==null){throw new ArgumentNullException(nameof(gameView));}
            Type type=gameView.GetType();const BindingFlags instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
            MethodInfo select=type.GetMethod("SizeSelectionCallback",instance);
            MethodInfo update=type.GetMethod("UpdateZoomAreaAndParent",instance);
            PropertyInfo target=type.GetProperty("targetRenderSize",instance);
            PropertyInfo view=type.GetProperty("viewInWindow",instance);
            PropertyInfo backing=type.GetProperty("backingScale",instance);
            FieldInfo zoom=type.GetField("m_ZoomArea",instance);
            FieldInfo defaultScale=type.GetField("m_defaultScale",instance);
            MethodInfo enforce=type.GetMethod("EnforceZoomAreaConstraints",instance);
            if(select==null||update==null||target==null||view==null||backing==null||zoom==null||defaultScale==null||enforce==null){
                throw new MissingMemberException("Unity 6000.5 Game Viewのウィンドウ解像度APIを解決できません。");
            }
            select.Invoke(gameView,new object[]{FreeAspectSizeIndex,null});
            update.Invoke(gameView,null);
            Vector2 expected=CalculateWindowTarget(((Rect)view.GetValue(gameView)).size,(float)backing.GetValue(gameView));
            Vector2 actual=(Vector2)target.GetValue(gameView);
            if(Mathf.Abs(actual.x-expected.x)>2||Mathf.Abs(actual.y-expected.y)>2){
                throw new InvalidOperationException($"Free AspectがGame Viewへ追従しません。expected={expected}, actual={actual}");
            }
            object area=zoom.GetValue(gameView);
            MethodInfo setTransform=area?.GetType().GetMethod("SetTransform",instance,null,
                new[]{typeof(Vector2),typeof(Vector2)},null);
            if(setTransform==null){throw new MissingMethodException("Unity 6000.5 ZoomableArea.SetTransformを解決できません。");}
            defaultScale.SetValue(gameView,1f);setTransform.Invoke(area,new object[]{Vector2.zero,Vector2.one});
            enforce.Invoke(gameView,null);gameView.Repaint();return actual;
        }

        internal static void RestoreSizeIndex(EditorWindow gameView,int sizeIndex){
            if(gameView==null||sizeIndex<0){return;}
            Type type=gameView.GetType();const BindingFlags instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
            MethodInfo select=type.GetMethod("SizeSelectionCallback",instance);
            if(select==null){throw new MissingMemberException("Unity 6000.5 Game ViewのSizeSelectionCallbackを解決できません。");}
            select.Invoke(gameView,new object[]{sizeIndex,null});gameView.Repaint();
        }
    }

    /// <summary>EarthToMoon専用のファイル要求ブリッジ。既存のOmni自動化コードは変更しません。</summary>
    [InitializeOnLoad]
    public static class EarthToMoonAutomation{
        private const string Request="Temp/EarthToMoon/request.txt";
        private const string Response="Temp/EarthToMoon/response.txt";
        private const string PreviewSessionKey="Omni.EarthToMoon.PlaySurfacePreview";
        private const string CameraIsolationSessionKey="Omni.EarthToMoon.IsolateGameCameras";
        private const string ScreenshotRelativePath="Logs/EarthToMoon/Live/current.png";
        private const double ScreenshotTimeoutSeconds=30.0;
        private const double AcceptanceCaptureTimeoutSeconds=30.0;
        private const int AcceptanceSettledRenderCount=30;
        private static double s_Next;
        private static EditorWindow s_SurfaceView;
        private static VisualElement s_SurfaceHud;
        private static bool s_SurfaceViewWasMaximized;
        private static StyleEnum<DisplayStyle> s_SurfaceHudDisplay;
        private static EditorWindow s_InteractiveGameView;
        private static int s_PreviousGameViewSizeIndex=-1;
        private static readonly Dictionary<Light,LightShadows> s_ShadowDiagnosticState=new();
        private static readonly Dictionary<MeshRenderer,ShadowCastingMode> s_ShadowCasterDiagnosticState=new();
        private static readonly Dictionary<MeshRenderer,bool> s_ShadowReceiverDiagnosticState=new();
        private static readonly Dictionary<Camera,bool> s_OtherCameraState=new();
        private static readonly Dictionary<AudioListener,bool> s_OtherAudioListenerState=new();
        private static readonly Dictionary<MeshRenderer,bool> s_FoundationDiagnosticState=new();
        private static string s_PendingScreenshotPath;
        private static double s_PendingScreenshotDeadline;
        private static AcceptanceCaptureRequest s_AcceptanceCapture;
        private sealed class AcceptanceCaptureRequest{
            public string RunId;
            public double TimeSeconds;
            public string FrameLabel;
            public int RequiredRenderCount;
            public bool FoundationEnabled;
            public bool ShadowsEnabled;
            public string RelativePath;
            public Camera Camera;
            public EarthToMoonDirector Director;
            public double PreviousTimeSeconds;
            public bool WasPlaying;
            public int RenderCount;
            public int CapturedAtFrame;
            public bool CaptureScheduled;
            public double Deadline;
        }

        [Serializable]
        private sealed class AcceptanceCaptureMetadata{
            public string runId;
            public double requestedTimeSeconds;
            public double actualTimeSeconds;
            public string frameLabel;
            public int requiredRenderCount;
            public int observedRenderCount;
            public int unityFrame;
            public string camera;
            public bool foundationEnabled;
            public bool shadowsEnabled;
            public int shadowLightCount;
            public int shadowRendererCount;
            public int foundationRendererCount;
            public string imagePath;
        }

        [Serializable]
        private sealed class StandardAcceptanceCaptureMetadata{
            public string runId;
            public double requestedTimeSeconds;
            public double actualTimeSeconds;
            public string camera;
            public string imagePath;
        }
        static EarthToMoonAutomation(){
            EditorApplication.update+=Poll;
            EditorApplication.playModeStateChanged+=state=>{
                if(state==PlayModeStateChange.ExitingPlayMode){CancelPendingScreenshot("Playモードが終了したためGame View captureを中止しました。");RestoreSurfaceInspection();RestoreGameViewSize();RestoreShadowDiagnostic();RestoreFoundationDiagnostic();RestoreCameraIsolation();SessionState.EraseBool(CameraIsolationSessionKey);}
                if(state==PlayModeStateChange.EnteredPlayMode){EditorApplication.delayCall+=()=>{FitLoadedGameView();IsolateEarthToMoonCameras();};}
            };
            AssemblyReloadEvents.beforeAssemblyReload+=()=>CancelPendingScreenshot("Assembly reloadのためGame View captureを中止しました。");
            AssemblyReloadEvents.beforeAssemblyReload+=()=>CancelAcceptanceCapture("Assembly reloadのため受入撮影を中止しました。");
            AssemblyReloadEvents.beforeAssemblyReload+=RestoreSurfaceInspection;
            AssemblyReloadEvents.beforeAssemblyReload+=RestoreGameViewSize;
            AssemblyReloadEvents.beforeAssemblyReload+=RestoreShadowDiagnostic;
            AssemblyReloadEvents.beforeAssemblyReload+=RestoreFoundationDiagnostic;
            AssemblyReloadEvents.beforeAssemblyReload+=RestoreCameraIsolation;
        }
        private static void Poll(){
            if(SessionState.GetBool(PreviewSessionKey,false)&&EditorApplication.isPlaying&&!EditorApplication.isCompiling){
                SessionState.EraseBool(PreviewSessionKey);GetDirector().SelectSequence(true);
                Debug.Log("EarthToMoon: 月面512m試作を月側確認モードで再生します。");
            }
            if(PollAcceptanceCapture()){return;}
            if(PollPendingScreenshot()){return;}
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(!File.Exists(Request)){return;}
            string text=File.ReadAllText(Request).Trim();File.Delete(Request);
            try{
                string result="OK";
                if(text=="build"){EarthToMoonBuilder.Build();}
                else if(text=="regenerate"){result=EarthToMoonGenerationValidation.Run();}
                else if(text=="route"){EarthToMoonJourneyBuilder.RebuildRoute();}
                else if(text=="timeline-clean"){result=EarthToMoonJourneyBuilder.CleanTimelineSubAssets();}
                else if(text=="status"){var d=GetDirector();result="Project="+Application.dataPath+"\nScene="+d.gameObject.scene.path+"\nPlayMode="+EditorApplication.isPlaying+"\nPreview="+d.Definition.LunarPreview+"\nTime="+d.TimeSeconds+"\nCamera="+d.CameraPose.LocalPosition+"\nBake="+d.GetComponent<L.BakePlaybackController>().FirstRejection+"\n"+FoundationStatus(d);}
                else if(text.StartsWith("acceptance-capture:",StringComparison.Ordinal)){
                    BeginAcceptanceCapture(text);return;
                }
                else if(text.StartsWith("standard-acceptance-capture:",StringComparison.Ordinal)){
                    result=CaptureStandardAcceptanceFrame(text);
                }
                else if(text=="screenshot"){
                    if(!EditorApplication.isPlaying){throw new InvalidOperationException("Game画面取得にはPlayモードが必要です。");}
                    BeginScreenshot();return;
                }
                else if(text=="standard-build"){EarthToMoonStandardComparisonBuilder.Build();}
                else if(text=="surface-trial"){EarthToMoonSurfaceTrialBuilder.Build();}
                else if(text=="surface-migrate"){EarthToMoonProceduralMigration.Apply();}
                else if(text=="surface-validate"){result=EarthToMoonProceduralMigration.ValidateStoredScene();}
                else if(text=="surface-ground"){result=EarthToMoonProceduralMigration.PlaceGroundProbe();}
                else if(text=="surface-state"){result=EarthToMoonProceduralMigration.RuntimeState();}
                else if(text=="surface-view-on"){result=SetSurfaceInspection(true);}
                else if(text=="surface-view-off"){result=SetSurfaceInspection(false);}
                else if(text=="diagnostic-shadows-off"){result=SetShadowDiagnostic(false);}
                else if(text=="diagnostic-shadows-restore"){result=SetShadowDiagnostic(true);}
                else if(text=="diagnostic-foundation-off"){result=SetFoundationDiagnostic(false);}
                else if(text=="diagnostic-foundation-restore"){result=SetFoundationDiagnostic(true);}
                else if(text=="surface-profile"){
                    // EarthToMoon地上の短時間診断専用です。1,000フレームの性能受入とは分けます。
                    string path=Path.GetFullPath("Logs/PlanetSurface/EarthToMoon.Diagnostic."+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+".data");
                    Omni.Editor.Performance.OmniProfilerCaptureSession.BeginPlayModeCpuOnly(path,5,30,(success,message)=>{
                        string report=Omni.PlanetSurface.SurfaceVerificationLog.Format(message+"; diagnosticOnly=true; validForAcceptance=false; warmup=5; sample=30; profileEditor=false",DateTimeOffset.UtcNow);
                        File.WriteAllText(Response,(success?"OK\n":"ERROR\n")+report);
                    });
                    return;
                }
                else if(text=="validate"){result=Validate();}
                else if(text=="player"){result=BuildPlayer();}
                else if(text=="standard-player"){result=BuildStandardPlayer();}
                else if(text=="play"){EditorApplication.isPlaying=true;}
                else if(text=="show"){ShowAndReplay();}
                else if(text=="preview"){PlayLunarSurfacePreview();}
                else if(text=="stop"){EditorApplication.isPlaying=false;}
                else if(text=="toggle-pause"){
                    if(!EditorApplication.isPlaying){throw new InvalidOperationException("再生切替にはPlayモードが必要です。");}
                    GetDirector().TogglePause();
                }
                else if(text.StartsWith("seek:")){double t=double.Parse(text.Substring(5),System.Globalization.CultureInfo.InvariantCulture);GetDirector().Seek(t);}
                else{throw new ArgumentException("Unknown EarthToMoon command");}
                File.WriteAllText(Response,"OK\n"+result);
            }catch(Exception e){File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);}
        }

        /// <summary>EarthToMoonのGame Viewを要求し、PNGの書込み完了後にだけ応答します。</summary>
        private static void BeginScreenshot(){
            if(!string.IsNullOrEmpty(s_PendingScreenshotPath)){
                throw new InvalidOperationException("前のGame View captureが完了していません。");
            }
            string path=Path.GetFullPath(ScreenshotRelativePath);
            string directory=Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            if(File.Exists(path)){File.Delete(path);}
            s_PendingScreenshotPath=path;
            s_PendingScreenshotDeadline=EditorApplication.timeSinceStartup+ScreenshotTimeoutSeconds;
            // Unity EditorのScreenCaptureはプロジェクト相対パスで正常にGame Viewへ接続する。
            // 完了監視だけ絶対パスを使い、カレントディレクトリの解釈差を持ち込まない。
            ScreenCapture.CaptureScreenshot(ScreenshotRelativePath);
            s_InteractiveGameView?.Repaint();
        }

        /// <summary>非同期ScreenCaptureがPNG終端まで保存したことをEditor更新ごとに確認します。</summary>
        private static bool PollPendingScreenshot(){
            if(string.IsNullOrEmpty(s_PendingScreenshotPath)){return false;}
            // Timeline停止中はGame Viewが自然再描画されず、ScreenCapture要求が次フレームを
            // 待ち続ける。capture待機中だけ再描画し、同じ固定時刻の画像を生成させる。
            s_InteractiveGameView?.Repaint();
            if(IsCompletePngFile(s_PendingScreenshotPath)){
                var file=new FileInfo(s_PendingScreenshotPath);
                CompletePendingScreenshot(true,"Game view capture completed: "+s_PendingScreenshotPath+"; bytes="+file.Length);
                return true;
            }
            if(EditorApplication.timeSinceStartup>=s_PendingScreenshotDeadline){
                CompletePendingScreenshot(false,"Game view capture did not complete within "+ScreenshotTimeoutSeconds+" seconds: "+s_PendingScreenshotPath);
            }
            return true;
        }

        /// <summary>PNG署名と最終IEND chunkを確認し、途中書込みを完了扱いしません。</summary>
        internal static bool IsCompletePngFile(string path){
            if(string.IsNullOrEmpty(path)||!File.Exists(path)){return false;}
            try{
                using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                if(stream.Length<20){return false;}
                Span<byte> signature=stackalloc byte[8];
                if(stream.Read(signature)!=signature.Length||
                    signature[0]!=137||signature[1]!=80||signature[2]!=78||signature[3]!=71||
                    signature[4]!=13||signature[5]!=10||signature[6]!=26||signature[7]!=10){return false;}
                stream.Seek(-12,SeekOrigin.End);
                Span<byte> end=stackalloc byte[12];
                if(stream.Read(end)!=end.Length){return false;}
                return end[0]==0&&end[1]==0&&end[2]==0&&end[3]==0&&
                    end[4]==73&&end[5]==69&&end[6]==78&&end[7]==68&&
                    end[8]==174&&end[9]==66&&end[10]==96&&end[11]==130;
            }catch(IOException){return false;}
            catch(UnauthorizedAccessException){return false;}
        }

        private static void CancelPendingScreenshot(string reason){
            if(string.IsNullOrEmpty(s_PendingScreenshotPath)){return;}
            CompletePendingScreenshot(false,reason);
        }

        private static void CompletePendingScreenshot(bool success,string message){
            s_PendingScreenshotPath=null;s_PendingScreenshotDeadline=0;
            File.WriteAllText(Response,(success?"OK\n":"ERROR\n")+message);
        }

        /// <summary>seek後の対象Camera描画回数を数え、同じ固定時刻を一意な受入画像へ保存します。</summary>
        private static void BeginAcceptanceCapture(string command){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("受入撮影にはPlayモードが必要です。");}
            if(s_AcceptanceCapture!=null||!string.IsNullOrEmpty(s_PendingScreenshotPath)){
                throw new InvalidOperationException("別のEarthToMoon撮影が進行中です。");
            }
            if(s_ShadowDiagnosticState.Count>0||s_ShadowCasterDiagnosticState.Count>0||s_FoundationDiagnosticState.Count>0){
                throw new InvalidOperationException("既存の影またはFoundation診断を復元してから受入撮影を開始してください。");
            }

            AcceptanceCaptureRequest request=ParseAcceptanceCaptureCommand(command);
            string fullPath=Path.GetFullPath(request.RelativePath);
            string metadataPath=Path.ChangeExtension(fullPath,".json");
            if(File.Exists(fullPath)||File.Exists(metadataPath)){
                throw new IOException("受入証跡を上書きできません。新しいRun IDを使用してください: "+fullPath);
            }

            EarthToMoonDirector director=GetDirector();
            if(director.Definition.LunarPreview){
                throw new InvalidOperationException("受入撮影はEarthToMoon本編で実行してください。previewでは実行できません。");
            }
            Camera camera=director.RenderCamera;
            if(camera==null||!camera.enabled||!camera.gameObject.activeInHierarchy){
                throw new InvalidOperationException("EarthToMoonの有効なRender Cameraが見つかりません。");
            }

            request.Camera=camera;
            request.Director=director;
            request.PreviousTimeSeconds=director.TimeSeconds;
            request.WasPlaying=director.Playing;
            request.Deadline=EditorApplication.timeSinceStartup+AcceptanceCaptureTimeoutSeconds;
            try{
                director.Seek(request.TimeSeconds);
                SetAcceptanceShadowState(director,request.ShadowsEnabled);
                SetAcceptanceFoundationState(director,request.FoundationEnabled);
                s_AcceptanceCapture=request;
                RenderPipelineManager.beginCameraRendering+=OnAcceptanceCameraRendering;
                RenderPipelineManager.endCameraRendering+=OnAcceptanceCameraRendered;
                EditorApplication.QueuePlayerLoopUpdate();
                s_InteractiveGameView?.Repaint();
            }catch{
                RestoreAcceptanceCaptureState(request);
                throw;
            }
        }

        private static void OnAcceptanceCameraRendering(ScriptableRenderContext _,Camera camera){
            AcceptanceCaptureRequest request=s_AcceptanceCapture;
            if(request==null||camera!=request.Camera){return;}
            ApplyAcceptanceShadowOverride(request);
        }

        private static void ApplyAcceptanceShadowOverride(AcceptanceCaptureRequest request){
            foreach(Light light in s_ShadowDiagnosticState.Keys){
                if(light!=null){light.shadows=request.ShadowsEnabled?LightShadows.Soft:LightShadows.None;}
            }
            foreach(MeshRenderer renderer in s_ShadowCasterDiagnosticState.Keys){
                if(renderer==null){continue;}
                renderer.shadowCastingMode=request.ShadowsEnabled?ShadowCastingMode.On:ShadowCastingMode.Off;
                renderer.receiveShadows=request.ShadowsEnabled;
            }
        }

        private static void SetAcceptanceShadowState(EarthToMoonDirector director,bool enabled){
            foreach(GameObject root in director.gameObject.scene.GetRootGameObjects()){
                foreach(Light light in root.GetComponentsInChildren<Light>(true)){
                    s_ShadowDiagnosticState[light]=light.shadows;
                    light.shadows=enabled
                        ? light.shadows==LightShadows.None?LightShadows.Soft:light.shadows
                        : LightShadows.None;
                }
                foreach(MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true)){
                    s_ShadowCasterDiagnosticState[renderer]=renderer.shadowCastingMode;
                    s_ShadowReceiverDiagnosticState[renderer]=renderer.receiveShadows;
                    renderer.shadowCastingMode=enabled?ShadowCastingMode.On:ShadowCastingMode.Off;
                    renderer.receiveShadows=enabled;
                }
            }
            if(s_ShadowDiagnosticState.Count==0){throw new InvalidOperationException("EarthToMoonのLightが見つかりません。");}
            if(s_ShadowCasterDiagnosticState.Count==0){throw new InvalidOperationException("EarthToMoonのMeshRendererが見つかりません。");}
            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
        }

        private static void SetAcceptanceFoundationState(EarthToMoonDirector director,bool enabled){
            foreach(GameObject root in director.gameObject.scene.GetRootGameObjects()){
                foreach(MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true)){
                    if(renderer.name!="Foundation"||renderer.GetComponent<Omni.Logical.RadialRigidAnchor>()==null){continue;}
                    s_FoundationDiagnosticState[renderer]=renderer.enabled;
                    renderer.enabled=enabled;
                }
            }
            if(s_FoundationDiagnosticState.Count==0){throw new InvalidOperationException("EarthToMoonのFoundationが見つかりません。");}
            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
        }

        private static bool PollAcceptanceCapture(){
            AcceptanceCaptureRequest request=s_AcceptanceCapture;
            if(request==null){return false;}
            if(EditorApplication.timeSinceStartup>=request.Deadline){
                CompleteAcceptanceCapture(false,
                    $"受入撮影が{AcceptanceCaptureTimeoutSeconds}秒以内に完了しませんでした。"+
                    $" rendered={request.RenderCount}/{request.RequiredRenderCount}");
                return true;
            }
            EditorApplication.QueuePlayerLoopUpdate();
            s_InteractiveGameView?.Repaint();
            return true;
        }

        private static void OnAcceptanceCameraRendered(ScriptableRenderContext _,Camera camera){
            AcceptanceCaptureRequest request=s_AcceptanceCapture;
            if(request==null||request.CaptureScheduled||camera!=request.Camera){return;}
            request.RenderCount++;
            if(request.RenderCount<request.RequiredRenderCount){return;}
            request.CaptureScheduled=true;
            request.CapturedAtFrame=Time.frameCount;
            EditorApplication.delayCall+=CaptureAcceptanceFrame;
        }

        private static void CaptureAcceptanceFrame(){
            AcceptanceCaptureRequest request=s_AcceptanceCapture;
            if(request==null){return;}
            try{
                string fullPath=Path.GetFullPath(request.RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                ApplyAcceptanceShadowOverride(request);
                ValidateAcceptanceState(request);
                CaptureCameraPng(request.Camera,fullPath);
                var metadata=new AcceptanceCaptureMetadata{
                    runId=request.RunId,
                    requestedTimeSeconds=request.TimeSeconds,
                    actualTimeSeconds=request.Director.TimeSeconds,
                    frameLabel=request.FrameLabel,
                    requiredRenderCount=request.RequiredRenderCount,
                    observedRenderCount=request.RenderCount,
                    unityFrame=request.CapturedAtFrame,
                    camera=request.Camera.name,
                    foundationEnabled=request.FoundationEnabled,
                    shadowsEnabled=request.ShadowsEnabled,
                    shadowLightCount=s_ShadowDiagnosticState.Count,
                    shadowRendererCount=s_ShadowCasterDiagnosticState.Count,
                    foundationRendererCount=s_FoundationDiagnosticState.Count,
                    imagePath=request.RelativePath.Replace('\\','/'),
                };
                File.WriteAllText(Path.ChangeExtension(fullPath,".json"),JsonUtility.ToJson(metadata,true));
                CompleteAcceptanceCapture(true,
                    $"Acceptance capture completed: {fullPath}; time={request.Director.TimeSeconds:R}; "+
                    $"rendered={request.RenderCount}; unityFrame={request.CapturedAtFrame}");
            }catch(Exception error){CompleteAcceptanceCapture(false,error.ToString());}
        }

        private static void ValidateAcceptanceState(AcceptanceCaptureRequest request){
            foreach(Light light in s_ShadowDiagnosticState.Keys){
                if(light==null||(request.ShadowsEnabled?light.shadows==LightShadows.None:light.shadows!=LightShadows.None)){
                    throw new InvalidOperationException("受入撮影のLight影状態が要求条件と一致しません。");
                }
            }
            foreach(MeshRenderer renderer in s_ShadowCasterDiagnosticState.Keys){
                if(renderer==null||renderer.shadowCastingMode!=(request.ShadowsEnabled?ShadowCastingMode.On:ShadowCastingMode.Off)||
                    renderer.receiveShadows!=request.ShadowsEnabled){
                    throw new InvalidOperationException("受入撮影のRenderer影状態が要求条件と一致しません。");
                }
            }
            foreach(MeshRenderer renderer in s_FoundationDiagnosticState.Keys){
                if(renderer==null||renderer.enabled!=request.FoundationEnabled){
                    throw new InvalidOperationException("受入撮影のFoundation状態が要求条件と一致しません。");
                }
            }
        }

        private static void CaptureCameraPng(Camera camera,string path){
            const int width=1280,height=720;
            RenderTexture previousTarget=camera.targetTexture;
            RenderTexture previousActive=RenderTexture.active;
            var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32);
            var image=new Texture2D(width,height,TextureFormat.RGBA32,false);
            try{
                target.Create();camera.targetTexture=target;RenderTexture.active=target;
                camera.Render();image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();
                File.WriteAllBytes(path,image.EncodeToPNG());
            }finally{
                camera.targetTexture=previousTarget;RenderTexture.active=previousActive;
                UnityEngine.Object.DestroyImmediate(image);target.Release();UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static void CancelAcceptanceCapture(string reason){
            if(s_AcceptanceCapture==null){return;}
            CompleteAcceptanceCapture(false,reason);
        }

        private static void CompleteAcceptanceCapture(bool success,string message){
            AcceptanceCaptureRequest request=s_AcceptanceCapture;
            s_AcceptanceCapture=null;
            RenderPipelineManager.beginCameraRendering-=OnAcceptanceCameraRendering;
            RenderPipelineManager.endCameraRendering-=OnAcceptanceCameraRendered;
            RestoreAcceptanceCaptureState(request);
            File.WriteAllText(Response,(success?"OK\n":"ERROR\n")+message);
        }

        private static void RestoreAcceptanceCaptureState(AcceptanceCaptureRequest request){
            RestoreShadowDiagnostic();RestoreFoundationDiagnostic();
            if(request?.Director==null){return;}
            request.Director.Seek(request.PreviousTimeSeconds);
            if(request.WasPlaying&&!request.Director.Playing){request.Director.TogglePause();}
        }

        internal static string BuildAcceptanceCaptureRelativePath(string command)=>
            ParseAcceptanceCaptureCommand(command).RelativePath.Replace('\\','/');

        internal static string BuildStandardAcceptanceCaptureRelativePath(string command){
            ParseStandardAcceptanceCaptureCommand(command,out string runId,out double timeSeconds);
            string timeLabel=timeSeconds.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture).Replace('.','p');
            return Path.Combine("Logs","EarthToMoon","Acceptance",runId,$"standard-t{timeLabel}.png").Replace('\\','/');
        }

        private static string CaptureStandardAcceptanceFrame(string command){
            ParseStandardAcceptanceCaptureCommand(command,out string runId,out double requestedTime);
            EarthToMoonStandardComparisonPath path=UnityEngine.Object.FindFirstObjectByType<EarthToMoonStandardComparisonPath>();
            if(path==null||path.gameObject.scene.path!=EarthToMoonStandardComparisonBuilder.ScenePath){
                throw new InvalidOperationException("EarthToMoon StandardComparison Sceneを開いてから撮影してください。");
            }
            Camera camera=path.GetComponent<Camera>();
            if(camera==null||!camera.enabled||!camera.gameObject.activeInHierarchy){
                throw new InvalidOperationException("StandardComparisonの有効なCameraが見つかりません。");
            }
            string relativePath=BuildStandardAcceptanceCaptureRelativePath(command);
            string fullPath=Path.GetFullPath(relativePath);
            string metadataPath=Path.ChangeExtension(fullPath,".json");
            if(File.Exists(fullPath)||File.Exists(metadataPath)){
                throw new IOException("Standard受入証跡を上書きできません。新しいRun IDを使用してください: "+fullPath);
            }
            double previousTime=path.TimeSeconds;
            try{
                path.Sample(requestedTime);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                CaptureCameraPng(camera,fullPath);
                var metadata=new StandardAcceptanceCaptureMetadata{
                    runId=runId,
                    requestedTimeSeconds=requestedTime,
                    actualTimeSeconds=path.TimeSeconds,
                    camera=camera.name,
                    imagePath=relativePath,
                };
                File.WriteAllText(metadataPath,JsonUtility.ToJson(metadata,true));
                return $"Standard acceptance capture completed: {fullPath}; time={path.TimeSeconds:R}; camera={camera.name}";
            }finally{
                path.Sample(previousTime);
            }
        }

        private static void ParseStandardAcceptanceCaptureCommand(string command,out string runId,out double timeSeconds){
            string[] parts=(command??string.Empty).Split(':');
            if(parts.Length!=3||parts[0]!="standard-acceptance-capture"){
                throw new ArgumentException("Standard受入撮影コマンド形式が不正です。",nameof(command));
            }
            runId=parts[1];
            ValidateAcceptanceRunId(runId,command);
            if(!double.TryParse(parts[2],System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,out timeSeconds)||
                !double.IsFinite(timeSeconds)||timeSeconds<0||timeSeconds>14){
                throw new ArgumentException("Standard受入撮影時刻は0〜14秒で指定してください。",nameof(command));
            }
        }

        private static AcceptanceCaptureRequest ParseAcceptanceCaptureCommand(string command){
            string[] parts=(command??string.Empty).Split(':');
            if(parts.Length!=6||parts[0]!="acceptance-capture"){
                throw new ArgumentException("受入撮影コマンド形式が不正です。",nameof(command));
            }
            string runId=parts[1];
            ValidateAcceptanceRunId(runId,command);
            double timeSeconds;
            if(!double.TryParse(parts[2],System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,out timeSeconds)||
                !double.IsFinite(timeSeconds)||timeSeconds<0||timeSeconds>999){
                throw new ArgumentException("撮影時刻が不正です。",nameof(command));
            }
            int renderCount=parts[3] switch{
                "first"=>1,
                "settled"=>AcceptanceSettledRenderCount,
                _=>throw new ArgumentException("frameはfirstまたはsettledを指定してください。",nameof(command)),
            };
            bool foundationEnabled=parts[4] switch{
                "foundation-on"=>true,
                "foundation-off"=>false,
                _=>throw new ArgumentException("Foundation条件が不正です。",nameof(command)),
            };
            bool shadowsEnabled=parts[5] switch{
                "shadows-on"=>true,
                "shadows-off"=>false,
                _=>throw new ArgumentException("影条件が不正です。",nameof(command)),
            };
            string timeLabel=timeSeconds.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture).Replace('.','p');
            string fileName=$"t{timeLabel}-{parts[3]}-{parts[4]}-{parts[5]}.png";
            return new AcceptanceCaptureRequest{
                RunId=runId,TimeSeconds=timeSeconds,FrameLabel=parts[3],RequiredRenderCount=renderCount,
                FoundationEnabled=foundationEnabled,ShadowsEnabled=shadowsEnabled,
                RelativePath=Path.Combine("Logs","EarthToMoon","Acceptance",runId,fileName),
            };
        }

        private static void ValidateAcceptanceRunId(string runId,string command){
            if(string.IsNullOrWhiteSpace(runId)||runId.Length>64){throw new ArgumentException("Run IDが不正です。",nameof(command));}
            foreach(char value in runId){
                if(!char.IsLetterOrDigit(value)&&value!='-'&&value!='_'&&value!='.'){
                    throw new ArgumentException("Run IDには英数字、-、_、.だけを使用できます。",nameof(command));
                }
            }
        }
        /// <summary>実Playの外観確認中だけHUDを隠してGame Viewを広げます。Scene/Panel資産は保存しません。</summary>
        public static string SetSurfaceInspection(bool enabled){
            if(!enabled){RestoreSurfaceInspection();return InspectionMessage("Surface inspection restored.");}
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("外観確認用の表示切替はPlay中だけ使用できます。");}
            if(s_SurfaceView!=null){return InspectionMessage("Surface inspection is already active.");}
            var director=GetDirector();
            var hud=Array.Find(UnityEngine.Object.FindObjectsByType<EarthToMoonHud>(FindObjectsSortMode.None),
                item=>item.gameObject.scene==director.gameObject.scene);
            var document=hud!=null?hud.GetComponent<UIDocument>():null;
            var type=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if(type==null||document==null||document.rootVisualElement==null){
                throw new InvalidOperationException("Game Viewまたは対象SceneのHUDが見つかりません。");
            }
            s_SurfaceView=EditorWindow.GetWindow(type);s_SurfaceHud=document.rootVisualElement;
            s_SurfaceViewWasMaximized=s_SurfaceView.maximized;s_SurfaceHudDisplay=s_SurfaceHud.style.display;
            try{
                s_SurfaceHud.style.display=DisplayStyle.None;
                s_SurfaceView.Show();s_SurfaceView.maximized=true;s_SurfaceView.Focus();s_SurfaceView.Repaint();
            }catch{RestoreSurfaceInspection();throw;}
            return InspectionMessage("Surface inspection active; HUD hidden; Game View maximized; not a fixed-resolution performance capture.");
        }
        /// <summary>手動終了、Play停止、assembly reloadのいずれでも変更前の表示を復元します。</summary>
        private static void RestoreSurfaceInspection(){
            try{if(s_SurfaceHud!=null){s_SurfaceHud.style.display=s_SurfaceHudDisplay;}}
            finally{
                s_SurfaceHud=null;
                try{if(s_SurfaceView!=null){s_SurfaceView.maximized=s_SurfaceViewWasMaximized;s_SurfaceView.Repaint();}}
                finally{s_SurfaceView=null;}
            }
        }
        private static string InspectionMessage(string message)=>
            Omni.PlanetSurface.SurfaceVerificationLog.Format(message,DateTimeOffset.UtcNow);
        /// <summary>Foundationの保存値と実行時Renderer状態を、描画へ介入せず報告します。</summary>
        private static string FoundationStatus(EarthToMoonDirector director){
            MeshRenderer foundation=null;
            foreach(GameObject root in director.gameObject.scene.GetRootGameObjects()){
                foreach(MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true)){
                    if(renderer.name=="Foundation"&&renderer.enabled){foundation=renderer;break;}
                }
                if(foundation!=null){break;}
            }
            if(foundation==null){return "Foundation=<missing>";}
            Material material=foundation.sharedMaterial;
            var block=new MaterialPropertyBlock();foundation.GetPropertyBlock(block);
            MeshFilter filter=foundation.GetComponent<MeshFilter>();
            string color=material!=null&&material.HasProperty("_BaseColor")?material.GetColor("_BaseColor").ToString():"<none>";
            return "Foundation=enabled="+foundation.enabled+
                ", forceOff="+foundation.forceRenderingOff+
                ", material="+(material!=null?material.name:"<null>")+
                ", shader="+(material!=null&&material.shader!=null?material.shader.name:"<null>")+
                ", baseColor="+color+
                ", mpbEmpty="+block.isEmpty+
                ", mpbBaseColor="+block.GetColor("_BaseColor")+
                ", vertices="+(filter!=null&&filter.sharedMesh!=null?filter.sharedMesh.vertexCount:0)+
                ", bounds="+foundation.bounds.size;
        }
        /// <summary>EarthToMoonの実Game Viewで影由来かを切り分け、保存せず元のLight設定へ戻します。</summary>
        private static string SetShadowDiagnostic(bool restore){
            if(restore){RestoreShadowDiagnostic();return "EarthToMoon shadow diagnostic restored.";}
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("影診断はPlay中だけ使用できます。");}
            if(s_ShadowDiagnosticState.Count>0){return "EarthToMoon shadows are already disabled for diagnostics.";}
            var scene=GetDirector().gameObject.scene;
            foreach(GameObject root in scene.GetRootGameObjects()){
                foreach(Light light in root.GetComponentsInChildren<Light>(true)){
                    s_ShadowDiagnosticState[light]=light.shadows;light.shadows=LightShadows.None;
                }
            }
            return "EarthToMoon shadows disabled temporarily; lights="+s_ShadowDiagnosticState.Count+".";
        }
        private static void RestoreShadowDiagnostic(){
            foreach(var pair in s_ShadowDiagnosticState){if(pair.Key!=null){pair.Key.shadows=pair.Value;}}
            s_ShadowDiagnosticState.Clear();
            foreach(var pair in s_ShadowCasterDiagnosticState){if(pair.Key!=null){pair.Key.shadowCastingMode=pair.Value;}}
            s_ShadowCasterDiagnosticState.Clear();
            foreach(var pair in s_ShadowReceiverDiagnosticState){if(pair.Key!=null){pair.Key.receiveShadows=pair.Value;}}
            s_ShadowReceiverDiagnosticState.Clear();
            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
        }
        /// <summary>黒い領域がFoundationか下層地形かを、Play中の可視差分で切り分けます。</summary>
        private static string SetFoundationDiagnostic(bool restore){
            if(restore){RestoreFoundationDiagnostic();return "EarthToMoon Foundation diagnostic restored.";}
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Foundation診断はPlay中だけ使用できます。");}
            if(s_FoundationDiagnosticState.Count>0){return "EarthToMoon Foundation is already disabled for diagnostics.";}
            var scene=GetDirector().gameObject.scene;
            foreach(GameObject root in scene.GetRootGameObjects()){
                foreach(MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true)){
                    if(renderer.name!="Foundation"||!renderer.enabled){continue;}
                    s_FoundationDiagnosticState[renderer]=renderer.enabled;
                    renderer.enabled=false;
                }
            }
            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
            return "EarthToMoon Foundation disabled temporarily; renderers="+s_FoundationDiagnosticState.Count+".";
        }
        private static void RestoreFoundationDiagnostic(){
            foreach(var pair in s_FoundationDiagnosticState){if(pair.Key!=null){pair.Key.enabled=pair.Value;}}
            s_FoundationDiagnosticState.Clear();
            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
        }
        /// <summary>加算ロード済み診断SceneのCameraとAudioListenerを、EarthToMoonのPlay表示中だけ除外します。</summary>
        private static void IsolateEarthToMoonCameras(){
            if(!EditorApplication.isPlaying||!SessionState.GetBool(CameraIsolationSessionKey,false)){return;}
            var target=GetDirector().gameObject.scene;
            foreach(Camera camera in Camera.allCameras){
                if(camera==null||!camera.gameObject.scene.IsValid()||camera.gameObject.scene==target){continue;}
                if(!s_OtherCameraState.ContainsKey(camera)){s_OtherCameraState[camera]=camera.enabled;}
                camera.enabled=false;
            }
            foreach(AudioListener listener in UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include,FindObjectsSortMode.None)){
                if(listener==null||!listener.gameObject.scene.IsValid()||listener.gameObject.scene==target){continue;}
                if(!s_OtherAudioListenerState.ContainsKey(listener)){s_OtherAudioListenerState[listener]=listener.enabled;}
                listener.enabled=false;
            }
        }
        private static void RestoreCameraIsolation(){
            foreach(var pair in s_OtherCameraState){if(pair.Key!=null){pair.Key.enabled=pair.Value;}}
            s_OtherCameraState.Clear();
            foreach(var pair in s_OtherAudioListenerState){if(pair.Key!=null){pair.Key.enabled=pair.Value;}}
            s_OtherAudioListenerState.Clear();
        }
        /// <summary>このプロジェクトのGameビューを実ペイン解像度で表示し、上空からの本編を再生します。</summary>
        public static void ShowAndReplay(){
            SessionState.EraseBool(PreviewSessionKey);
            SessionState.SetBool(CameraIsolationSessionKey,true);
            GetDirector();
            ShowGameViewAndFit();
            EditorApplication.isPaused=false;
            if(EditorApplication.isPlaying){IsolateEarthToMoonCameras();GetDirector().SelectSequence(false);}
            else{EditorApplication.isPlaying=true;}
        }
        public static void PlayLunarSurfacePreview(){
            SessionState.SetBool(CameraIsolationSessionKey,true);
            ShowGameViewAndFit();
            if(EditorApplication.isPlaying){IsolateEarthToMoonCameras();GetDirector().SelectSequence(true);return;}
            SessionState.SetBool(PreviewSessionKey,true);EditorApplication.isPlaying=true;
        }
        /// <summary>開いているEarthToMoonのGame ViewをFree Aspect 1xにし、以後のサイズ変更へ追従させます。</summary>
        private static EditorWindow ShowGameViewAndFit(){
            var type=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if(type==null){throw new InvalidOperationException("Unity Gameビューを解決できません。");}
            var game=EditorWindow.GetWindow(type);game.Show();game.Focus();
            if(s_InteractiveGameView==null){s_InteractiveGameView=game;s_PreviousGameViewSizeIndex=EarthToMoonGameViewLayout.GetSelectedSizeIndex(game);}
            EarthToMoonGameViewLayout.UseWindowResolution(game);return game;
        }
        private static void FitLoadedGameView(){
            if(!EditorApplication.isPlaying||UnityEngine.Object.FindFirstObjectByType<EarthToMoonHud>(FindObjectsInactive.Include)==null){return;}
            ShowGameViewAndFit();
        }
        private static void RestoreGameViewSize(){
            EditorWindow game=s_InteractiveGameView;int sizeIndex=s_PreviousGameViewSizeIndex;
            s_InteractiveGameView=null;s_PreviousGameViewSizeIndex=-1;
            if(game!=null&&sizeIndex>=0){EarthToMoonGameViewLayout.RestoreSizeIndex(game,sizeIndex);}
        }
        public static string Validate(){
            var report=new StringBuilder();EarthToMoonDirector director=GetDirector();
            if(director==null){throw new InvalidOperationException("EarthToMoon Sceneを開いてください。");}
            if(director.Definition.Journey){return EarthToMoonJourneyValidation.Run(director);}
            Require(EarthToMoonMath.Read(EarthToMoonMath.Distance)==384400000,"Mean distance",report);
            Require(EarthToMoonMath.Read(EarthToMoonMath.MoonRadius)==1737400,"Moon radius",report);
            Require(EarthToMoonMath.Read(EarthToMoonMath.EarthRadius)==6371000,"Earth radius",report);
            foreach(double t in new[]{0d,14,41,50,50.4,50.8,51,54,67,69.8,70,70.2,75,28,84.99}){
                director.Seek(t);director.Definition.Sample(t,out L.Position3 expected,out L.Quaternion q);
                double error=EarthToMoonMath.Length(EarthToMoonMath.Subtract(director.CameraPose.LocalPosition,expected.Value));
                L.BakePlaybackController bake=director.GetComponent<L.BakePlaybackController>();
                string bakeStatus=bake==null?"BakeController=<missing>":
                    "GraphValid="+director.Timeline.playableGraph.IsValid()+
                    ", reports="+bake.ChannelStates.Count+
                    ", rejection="+bake.FirstRejection+
                    ", expected="+expected.Value+
                    ", actual="+director.CameraPose.LocalPosition;
                Require(error<0.05,"Timeline scrub "+t+" error="+error+"; "+bakeStatus,report);
                Require(!director.CameraPose.HasDetectedConflictingWriter,"Single writer "+t,report);
            }
            director.ReturnToFacility();L.Vector3 before=director.CameraPose.LocalPosition;director.Timeline.Evaluate();
            Require(before==director.CameraPose.LocalPosition&&director.Free,"Free camera exclusive ownership",report);
            L.Vector3 increment=EarthToMoonMath.Local(0.01,0,0);L.Vector3 moved=EarthToMoonMath.Add(before,increment);
            Require(EarthToMoonMath.Length(EarthToMoonMath.Subtract(moved,before))>0.00999,"Centimeter Logical resolution at Moon",report);
            foreach(MeshRenderer renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude)){
                Require(renderer.sharedMaterial!=null&&renderer.sharedMaterial.shader!=null,"Material "+renderer.name,report);
            }
            director.Seek(0);Directory.CreateDirectory("Logs/EarthToMoon");File.WriteAllText("Logs/EarthToMoon/validation.txt",report.ToString());return report.ToString();
        }
        private static void Require(bool condition,string name,StringBuilder report){if(!condition){throw new InvalidOperationException("FAIL: "+name);}report.AppendLine("PASS: "+name);}
        internal static EarthToMoonDirector GetDirector(){
            var scene=UnityEngine.SceneManagement.SceneManager.GetSceneByPath(EarthToMoonBuilder.ScenePath);
            if(!scene.IsValid()){scene=EditorSceneManager.OpenScene(EarthToMoonBuilder.ScenePath,OpenSceneMode.Additive);}
            foreach(var root in scene.GetRootGameObjects()){var director=root.GetComponentInChildren<EarthToMoonDirector>();if(director!=null){return director;}}
            throw new InvalidOperationException("EarthToMoonのDirectorを解決できません。");
        }
        public static string BuildStandardPlayer(){
            Directory.CreateDirectory("Build/EarthToMoonStandard");
            var options=new BuildPlayerOptions{scenes=new[]{EarthToMoonStandardComparisonBuilder.ScenePath},locationPathName="Build/EarthToMoonStandard/EarthToMoonStandard.exe",target=BuildTarget.StandaloneWindows64,options=BuildOptions.None};
            BuildReport report=BuildPipeline.BuildPlayer(options);
            if(report.summary.result!=BuildResult.Succeeded){throw new InvalidOperationException("Standard Windows build failed: "+report.summary.result);}
            return "Build/EarthToMoonStandard/EarthToMoonStandard.exe / "+report.summary.totalSize+" bytes";
        }
        public static string BuildPlayer(){
            GetDirector();AssetDatabase.SaveAssets();
            Debug.Log(Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation());
            Directory.CreateDirectory("Build/EarthToMoon");
            var options=new BuildPlayerOptions{scenes=new[]{EarthToMoonBuilder.ScenePath},locationPathName="Build/EarthToMoon/EarthToMoon.exe",target=BuildTarget.StandaloneWindows64,options=BuildOptions.None};
            BuildReport report=BuildPipeline.BuildPlayer(options);
            if(report.summary.result!=BuildResult.Succeeded){throw new InvalidOperationException("Windows build failed: "+report.summary.result);}
            return "Build/EarthToMoon/EarthToMoon.exe / "+report.summary.totalSize+" bytes";
        }
    }
}
