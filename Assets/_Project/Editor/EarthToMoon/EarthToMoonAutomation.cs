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
        private static double s_Next;
        static EarthToMoonAutomation(){EditorApplication.update+=Poll;}
        private static void Poll(){
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(!File.Exists(Request)){return;}
            string text=File.ReadAllText(Request).Trim();File.Delete(Request);
            try{
                string result="OK";
                if(text=="build"){EarthToMoonBuilder.Build();}
                else if(text=="standard-build"){EarthToMoonStandardComparisonBuilder.Build();}
                else if(text=="validate"){result=Validate();}
                else if(text=="player"){result=BuildPlayer();}
                else if(text=="standard-player"){result=BuildStandardPlayer();}
                else if(text=="play"){EditorApplication.isPlaying=true;}
                else if(text=="stop"){EditorApplication.isPlaying=false;}
                else if(text.StartsWith("seek:")){double t=double.Parse(text.Substring(5),System.Globalization.CultureInfo.InvariantCulture);UnityEngine.Object.FindAnyObjectByType<EarthToMoonDirector>().Seek(t);}
                else{throw new ArgumentException("Unknown EarthToMoon command");}
                File.WriteAllText(Response,"OK\n"+result);
            }catch(Exception e){File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);}
        }
        [MenuItem("Tools/Omni/Earth to Moon/Validate Lunar Gate")]
        public static void ValidateMenu(){Debug.Log(Validate());}
        public static string Validate(){
            var report=new StringBuilder();EarthToMoonDirector director=UnityEngine.Object.FindAnyObjectByType<EarthToMoonDirector>();
            if(director==null){throw new InvalidOperationException("EarthToMoon Sceneを開いてください。");}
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
            Directory.CreateDirectory("Build/EarthToMoon");
            var options=new BuildPlayerOptions{scenes=new[]{EarthToMoonBuilder.ScenePath},locationPathName="Build/EarthToMoon/EarthToMoon.exe",target=BuildTarget.StandaloneWindows64,options=BuildOptions.None};
            BuildReport report=BuildPipeline.BuildPlayer(options);
            if(report.summary.result!=BuildResult.Succeeded){throw new InvalidOperationException("Windows build failed: "+report.summary.result);}
            return "Build/EarthToMoon/EarthToMoon.exe / "+report.summary.totalSize+" bytes";
        }
    }
}
