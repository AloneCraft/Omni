using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Moon.Editor{
    /// <summary>
    /// Moon/Moon2 の受入専用mailbox。既存Editorを終了せず、実周回を記録して開いていたSceneを復元する。
    /// 要求は Temp/MoonGenericMesh-20261027/request.json。別の実行中には新規要求を拒否する。
    /// </summary>
    [InitializeOnLoad]
    public static class MoonMigrationAcceptance{
        private const string Prefix="Omni.MoonMigration.";
        private const string RequestPath="Temp/MoonGenericMesh-20261027/request.json";
        private static MoonMotionRecorder recorder;
        private static double nextPoll;
        [Serializable] private sealed class Request{public string id;public string action;public string scene;public bool motionOnly;public float startSeconds;public float endSeconds;public bool surfaceProbe;public bool downward;public float stationarySeconds;}
        [Serializable] private sealed class Scenes{public string[] paths;public bool[] loaded;public int active;}
        [Serializable] private sealed class Result{public string status;public string message;public string scene;public int frames;public int captures;}

        static MoonMigrationAcceptance(){EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=OnPlayModeChanged;}

        private static void Tick(){
            if(SessionState.GetBool(Prefix+"active",false)){
                if(EditorApplication.isPlaying){
                    if(recorder==null){
                        var tour=UnityEngine.Object.FindFirstObjectByType<MoonOrbitTour>();
                        var setup=UnityEngine.Object.FindFirstObjectByType<MoonStreamingSetup>();
                        if(tour!=null&&setup!=null&&setup.Initialized){
                            recorder=new GameObject("Moon migration motion observer").AddComponent<MoonMotionRecorder>();
                            double start=SessionState.GetFloat(Prefix+"start",0);if(start>0){tour.Seek(start);}
                            double stationary=SessionState.GetFloat(Prefix+"stationary",0);
                            if(stationary>0){
                                MoonWaypoint pose=MoonTourMath.Evaluate(MoonOrbitTour.Route,start,out _);
                                if(SessionState.GetBool(Prefix+"downward",false)){pose=new MoonWaypoint(pose.Name,pose.Seconds,pose.LatitudeDegrees,pose.LongitudeDegrees,pose.AltitudeMeters,pose.HeadingDegrees,90);}
                                tour.ManualPose=pose;tour.Paused=true;
                            }
                            recorder.Configure(tour,setup,SessionState.GetString(Prefix+"output",""),!SessionState.GetBool(Prefix+"motionOnly",false),
                                SessionState.GetFloat(Prefix+"end",0),SessionState.GetBool(Prefix+"probe",false),stationary);
                        }
                    }else if(recorder.Complete){
                        Finish(recorder.Failure==null?"Passed":"Failed",recorder.Failure??"The runtime tour completed.",recorder.Frames,recorder.Captures);
                    }
                }
                return;
            }
            if(EditorApplication.timeSinceStartup<nextPoll||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            nextPoll=EditorApplication.timeSinceStartup+0.5;
            if(!File.Exists(RequestPath)){return;}
            Request request;
            try{request=JsonUtility.FromJson<Request>(File.ReadAllText(RequestPath));File.Delete(RequestPath);}
            catch(Exception error){Debug.LogException(error);return;}
            if(request==null||string.IsNullOrEmpty(request.id)||!System.Text.RegularExpressions.Regex.IsMatch(request.id,"^[A-Za-z0-9][A-Za-z0-9._-]{0,95}$")){Debug.LogError("[MoonMigration] Invalid request ID.");return;}
            string output=Path.GetFullPath("TestResults/MoonGenericMesh/"+request.id);
            Directory.CreateDirectory(output);
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorSceneManager.GetActiveScene().isDirty){
                WriteResult(output,"Unavailable","Editor is playing or the active scene is dirty.");return;
            }
            if(request.action!="tour"){WriteResult(output,"Failed","Unknown action: "+request.action);return;}
            string scene=string.IsNullOrEmpty(request.scene)?MoonSceneBuilder.ScenePath:request.scene;
            if(scene!=MoonSceneBuilder.ScenePath&&scene!=MoonSceneBuilder.Folder+"/Moon2.unity"){WriteResult(output,"Failed","Scene is outside the Moon acceptance allowlist.");return;}
            SceneSetup[] current=EditorSceneManager.GetSceneManagerSetup();
            var saved=new Scenes{paths=new string[current.Length],loaded=new bool[current.Length],active=-1};
            for(int i=0;i<current.Length;i++){
                if(string.IsNullOrEmpty(current[i].path)||SceneManager.GetSceneByPath(current[i].path).isDirty){WriteResult(output,"Unavailable","Every open scene must be saved and clean.");return;}
                saved.paths[i]=current[i].path;saved.loaded[i]=current[i].isLoaded;if(current[i].isActive){saved.active=i;}
            }
            SessionState.SetString(Prefix+"scenes",JsonUtility.ToJson(saved));SessionState.SetString(Prefix+"output",output);
            SessionState.SetBool(Prefix+"motionOnly",request.motionOnly);
            SessionState.SetFloat(Prefix+"start",request.startSeconds);SessionState.SetFloat(Prefix+"end",request.endSeconds);
            SessionState.SetBool(Prefix+"probe",request.surfaceProbe);
            SessionState.SetFloat(Prefix+"stationary",Mathf.Clamp(request.stationarySeconds,0,120));
            SessionState.SetBool(Prefix+"downward",request.downward);
            SessionState.SetBool(Prefix+"active",true);
            try{
                EditorSceneManager.OpenScene(scene,OpenSceneMode.Single);
                WriteResult(output,"Running","Recording runtime motion; completion does not assert visual acceptance.");
                EditorApplication.isPlaying=true;
            }catch(Exception error){Finish("Failed",error.ToString(),0,0);}
        }

        private static void Finish(string status,string message,int frames,int captures){
            string output=SessionState.GetString(Prefix+"output","");
            WriteResult(output,status,message,frames,captures);
            SessionState.SetBool(Prefix+"restore",true);
            if(EditorApplication.isPlaying){EditorApplication.isPlaying=false;}else{Restore();}
        }

        private static void OnPlayModeChanged(PlayModeStateChange state){
            if(state!=PlayModeStateChange.EnteredEditMode||!SessionState.GetBool(Prefix+"active",false)){return;}
            if(!SessionState.GetBool(Prefix+"restore",false)){
                WriteResult(SessionState.GetString(Prefix+"output",""),"Unavailable","Play Mode ended before the tour completed.");
            }
            Restore();
        }

        private static void Restore(){
            try{
                var saved=JsonUtility.FromJson<Scenes>(SessionState.GetString(Prefix+"scenes","{}"));
                if(saved?.paths!=null&&saved.paths.Length>0){
                    var setup=new SceneSetup[saved.paths.Length];
                    for(int i=0;i<setup.Length;i++){setup[i]=new SceneSetup{path=saved.paths[i],isLoaded=saved.loaded[i],isActive=i==saved.active};}
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                }
            }catch(Exception error){WriteResult(SessionState.GetString(Prefix+"output",""),"Failed","Scene restoration failed: "+error);}
            finally{SessionState.SetBool(Prefix+"active",false);SessionState.SetBool(Prefix+"restore",false);recorder=null;}
        }

        private static void WriteResult(string output,string status,string message,int frames=0,int captures=0){
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"result.json"),JsonUtility.ToJson(new Result{status=status,message=message,
                scene=SceneManager.GetActiveScene().path,frames=frames,captures=captures},true));
        }
    }
}
