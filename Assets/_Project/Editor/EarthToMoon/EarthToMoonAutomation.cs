using System;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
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
        private static double s_Next;
        private static EditorWindow s_SurfaceView;
        private static VisualElement s_SurfaceHud;
        private static bool s_SurfaceViewWasMaximized;
        private static StyleEnum<DisplayStyle> s_SurfaceHudDisplay;
        private static EditorWindow s_InteractiveGameView;
        private static int s_PreviousGameViewSizeIndex=-1;
        static EarthToMoonAutomation(){
            EditorApplication.update+=Poll;
            EditorApplication.playModeStateChanged+=state=>{
                if(state==PlayModeStateChange.ExitingPlayMode){RestoreSurfaceInspection();RestoreGameViewSize();}
                if(state==PlayModeStateChange.EnteredPlayMode){EditorApplication.delayCall+=FitLoadedGameView;}
            };
            AssemblyReloadEvents.beforeAssemblyReload+=RestoreSurfaceInspection;
            AssemblyReloadEvents.beforeAssemblyReload+=RestoreGameViewSize;
        }
        private static void Poll(){
            if(SessionState.GetBool(PreviewSessionKey,false)&&EditorApplication.isPlaying&&!EditorApplication.isCompiling){
                SessionState.EraseBool(PreviewSessionKey);GetDirector().SelectSequence(true);
                Debug.Log("EarthToMoon: 月面512m試作を月側確認モードで再生します。");
            }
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
                else if(text=="status"){var d=GetDirector();result="Project="+Application.dataPath+"\nScene="+d.gameObject.scene.path+"\nPlayMode="+EditorApplication.isPlaying+"\nPreview="+d.Definition.LunarPreview+"\nTime="+d.TimeSeconds+"\nCamera="+d.CameraPose.LocalPosition+"\nBake="+d.GetComponent<L.BakePlaybackController>().FirstRejection;}
                else if(text=="screenshot"){
                    if(!EditorApplication.isPlaying){throw new InvalidOperationException("Game画面取得にはPlayモードが必要です。");}
                    Directory.CreateDirectory("Logs/EarthToMoon/Live");ScreenCapture.CaptureScreenshot("Logs/EarthToMoon/Live/current.png");result="Game view capture requested: Logs/EarthToMoon/Live/current.png";
                }
                else if(text=="standard-build"){EarthToMoonStandardComparisonBuilder.Build();}
                else if(text=="surface-trial"){EarthToMoonSurfaceTrialBuilder.Build();}
                else if(text=="surface-migrate"){EarthToMoonProceduralMigration.Apply();}
                else if(text=="surface-validate"){result=EarthToMoonProceduralMigration.ValidateStoredScene();}
                else if(text=="surface-ground"){result=EarthToMoonProceduralMigration.PlaceGroundProbe();}
                else if(text=="surface-state"){result=EarthToMoonProceduralMigration.RuntimeState();}
                else if(text=="surface-view-on"){result=SetSurfaceInspection(true);}
                else if(text=="surface-view-off"){result=SetSurfaceInspection(false);}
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
        [MenuItem("Tools/Omni/Earth to Moon/Validate Lunar Gate")]
        public static void ValidateMenu(){Debug.Log(Validate());}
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
        /// <summary>このプロジェクトのGameビューを実ペイン解像度で表示し、上空からの本編を再生します。</summary>
        [MenuItem("Tools/Omni/Earth to Moon/Show Game and Replay Main Journey")]
        public static void ShowAndReplay(){
            SessionState.EraseBool(PreviewSessionKey);
            GetDirector();
            ShowGameViewAndFit();
            EditorApplication.isPaused=false;
            if(EditorApplication.isPlaying){GetDirector().SelectSequence(false);}
            else{EditorApplication.isPlaying=true;}
        }
        [MenuItem("Tools/Omni/Earth to Moon/Play Lunar Surface Gate C Preview")]
        public static void PlayLunarSurfacePreview(){
            ShowGameViewAndFit();
            if(EditorApplication.isPlaying){GetDirector().SelectSequence(true);return;}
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
        [MenuItem("Tools/Omni/Earth to Moon/Build Windows Player")]
        public static void BuildPlayerMenu(){Debug.Log(BuildPlayer());}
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
