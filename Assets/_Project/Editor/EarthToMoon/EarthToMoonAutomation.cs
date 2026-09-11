using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon.Editor{
    /// <summary>EarthToMoon専用のファイル要求ブリッジ。既存のOmni自動化コードは変更しません。</summary>
    [InitializeOnLoad]
    public static class EarthToMoonAutomation{
        private const string Request="Temp/EarthToMoon/request.txt";
        private const string Response="Temp/EarthToMoon/response.txt";
        private const string PreviewSessionKey="Omni.EarthToMoon.PlaySurfacePreview";
        private static double s_Next;
        static EarthToMoonAutomation(){EditorApplication.update+=Poll;}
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
                else if(text=="status"){var d=GetDirector();result="Project="+Application.dataPath+"\nScene="+d.gameObject.scene.path+"\nPlayMode="+EditorApplication.isPlaying+"\nPreview="+d.Definition.LunarPreview+"\nTime="+d.TimeSeconds+"\nCamera="+d.CameraPose.LocalPosition+"\nBake="+d.GetComponent<L.BakePlaybackController>().FirstRejection;}
                else if(text=="screenshot"){
                    if(!EditorApplication.isPlaying){throw new InvalidOperationException("Game画面取得にはPlayモードが必要です。");}
                    Directory.CreateDirectory("Logs/EarthToMoon/Live");ScreenCapture.CaptureScreenshot("Logs/EarthToMoon/Live/current.png");result="Game view capture requested: Logs/EarthToMoon/Live/current.png";
                }
                else if(text=="standard-build"){EarthToMoonStandardComparisonBuilder.Build();}
                else if(text=="surface-trial"){EarthToMoonSurfaceTrialBuilder.Build();}
                else if(text=="validate"){result=Validate();}
                else if(text=="player"){result=BuildPlayer();}
                else if(text=="standard-player"){result=BuildStandardPlayer();}
                else if(text=="play"){EditorApplication.isPlaying=true;}
                else if(text=="show"){ShowAndReplay();}
                else if(text=="preview"){PlayLunarSurfacePreview();}
                else if(text=="stop"){EditorApplication.isPlaying=false;}
                else if(text.StartsWith("seek:")){double t=double.Parse(text.Substring(5),System.Globalization.CultureInfo.InvariantCulture);GetDirector().Seek(t);}
                else{throw new ArgumentException("Unknown EarthToMoon command");}
                File.WriteAllText(Response,"OK\n"+result);
            }catch(Exception e){File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);}
        }
        [MenuItem("Tools/Omni/Earth to Moon/Validate Lunar Gate")]
        public static void ValidateMenu(){Debug.Log(Validate());}
        /// <summary>このプロジェクトのGameビューを表示し、上空からの本編を再生します。</summary>
        [MenuItem("Tools/Omni/Earth to Moon/Show Game and Replay Main Journey")]
        public static void ShowAndReplay(){
            SessionState.EraseBool(PreviewSessionKey);
            GetDirector();
            var type=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if(type==null){throw new InvalidOperationException("Unity Gameビューを解決できません。");}
            var game=EditorWindow.GetWindow(type);game.Show();game.Focus();
            EditorApplication.isPaused=false;
            if(EditorApplication.isPlaying){GetDirector().SelectSequence(false);}
            else{EditorApplication.isPlaying=true;}
        }
        [MenuItem("Tools/Omni/Earth to Moon/Play Lunar Surface Gate C Preview")]
        public static void PlayLunarSurfacePreview(){
            if(EditorApplication.isPlaying){GetDirector().SelectSequence(true);return;}
            SessionState.SetBool(PreviewSessionKey,true);EditorApplication.isPlaying=true;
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
