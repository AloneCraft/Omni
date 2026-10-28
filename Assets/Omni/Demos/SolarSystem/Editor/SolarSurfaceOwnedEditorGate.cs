using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.SolarSystem.Editor{
    /// <summary>既存Playには介入せず、所有Play中だけ地表10段階を実行するEditor host。</summary>
    [InitializeOnLoad] public static class SolarSurfaceOwnedEditorGate{
        const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity",Key="SolarSurfaceOwnedEditorGate.State",OutputKey="SolarSurfaceOwnedEditorGate.Output";
        [Serializable] sealed class Receipt{public string status="Running",phase="entering",body,scene,rawBefore,rawAfter,error="",started,ended,packDirectory,packBefore,packAfter,sourceBefore,sourceAfter,leaseStatus="NotRequired";public bool pending,releaseRequested;public bool dirtyBefore,dirtyAfter,optionsEnabled,changedSceneReload,optionsRestoreConfirmed,restored,acceptancePassed;public int options,optionsDuring,pid;}
        static Receipt receipt;static string output;static double deadline;static SolarSurfacePlayerAcceptance host;static IDisposable lease;static SolarSystemDirector ownerDirector;static SolarSurfaceController ownerSurface;
        static SolarSurfaceOwnedEditorGate(){EditorApplication.update+=Tick;EditorApplication.quitting+=OnQuit;}
        static string State{get=>SessionState.GetString(Key,"");set=>SessionState.SetString(Key,value);}
        public static string Status()=>string.IsNullOrEmpty(State)?"idle":State+" "+SessionState.GetString(OutputKey,"");
        static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        public static string Start(string runId,int expectedPid,SolarBody body,string packDirectory=null){
            Require(string.IsNullOrEmpty(State),"gate active");
            Require(string.IsNullOrEmpty(SessionState.GetString("SolarEuropaRenderGate.State",""))&&string.IsNullOrEmpty(SessionState.GetString("SolarEstimatedRenderGate.State","")),"other gate active");
            Require(expectedPid==Process.GetCurrentProcess().Id,"Editor PID mismatch");
            Require(Regex.IsMatch(runId??"","^[A-Za-z0-9-]{1,64}$"),"invalid run ID");
            bool regular=SolarSurfaceCatalog.TryGet(body,out var published)&&published!=null&&published.Ready;
            SolarSurfaceDefinition pendingDefinition=null;
            if(regular){Require(SolarSurfaceCatalog.TryGet(body,out var def)&&def.Ready,"ready surface unavailable");Require(string.IsNullOrEmpty(packDirectory),"published bodies use their catalog location");if(!published.LocalTerrain){packDirectory=Path.GetFullPath(published.EditorLocation);Require(Directory.Exists(packDirectory),"published pack directory unavailable");}}
            else{pendingDefinition=CreatePending(body);if(pendingDefinition.LocalTerrain){Require(string.IsNullOrEmpty(packDirectory),"local pending definitions do not accept pack directories");}else{Require(!string.IsNullOrWhiteSpace(packDirectory)&&Directory.Exists(packDirectory),"pending pack directory unavailable");packDirectory=Path.GetFullPath(packDirectory);}}
            string packBefore=regular?(published.LocalTerrain?"NotRequired":HashPacks(packDirectory,published)):pendingDefinition.LocalTerrain?"NotRequired":HashPacks(packDirectory,pendingDefinition);
            string sourceBefore=HashSources();
            Require(!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating,"Editor unavailable or existing Play");
            var scene=SceneManager.GetActiveScene();Require(SceneManager.sceneCount==1&&scene.path==ScenePath&&!scene.isDirty,"one clean SolarSystem scene required");
            Require(UnityEngine.Object.FindObjectsByType<SolarSurfacePlayerAcceptance>(FindObjectsInactive.Include).Length==0,"existing acceptance host");
            string project=Path.GetFullPath(Path.GetDirectoryName(Application.dataPath));
            output=Path.Combine(project,"TestResults/SolarSystem/OwnedEditorSurface",body.ToString(),runId);
            Require(!Directory.Exists(output)&&!File.Exists(output),"output already exists");Directory.CreateDirectory(output);
            receipt=new Receipt{body=body.ToString(),pending=!regular,packDirectory=packDirectory,packBefore=packBefore,sourceBefore=sourceBefore,leaseStatus=regular?"NotRequired":"NotInstalled",scene=scene.path,dirtyBefore=scene.isDirty,rawBefore=Snapshot(),optionsEnabled=EditorSettings.enterPlayModeOptionsEnabled,options=(int)EditorSettings.enterPlayModeOptions,pid=expectedPid,started=DateTime.UtcNow.ToString("O")};
            receipt.optionsDuring=receipt.options&~(int)EnterPlayModeOptions.DisableSceneReload;
            receipt.changedSceneReload=receipt.optionsEnabled&&receipt.optionsDuring!=receipt.options;
            Save();SessionState.SetString(OutputKey,output);State="entering";deadline=EditorApplication.timeSinceStartup+1800;
            try{
                if(receipt.changedSceneReload)EditorSettings.enterPlayModeOptions=(EnterPlayModeOptions)receipt.optionsDuring;
                Require(!EditorSettings.enterPlayModeOptionsEnabled||(EditorSettings.enterPlayModeOptions&EnterPlayModeOptions.DisableSceneReload)==0,"owned scene reload option was not applied");
                EditorApplication.isPlaying=true;return "started "+output;
            }catch{RestoreOptions();Save();State="";SessionState.EraseString(OutputKey);throw;}
        }
        static bool IsPending(SolarBody body)=>body==SolarBody.Europa||body==SolarBody.Ganymede||body==SolarBody.Callisto||body==SolarBody.Enceladus||body==SolarBody.Tethys||body==SolarBody.Dione||body==SolarBody.Rhea||body==SolarBody.Iapetus||body==SolarBody.Ariel||body==SolarBody.Titania||body==SolarBody.Triton||body==SolarBody.Ceres||body==SolarBody.Pluto||body==SolarBody.Charon;
        static bool IsPendingLocal(SolarBody body)=>body==SolarBody.Io||body==SolarBody.Titan||body==SolarBody.Miranda||body==SolarBody.Umbriel||body==SolarBody.Oberon;
        static SolarSurfaceDefinition CreatePending(SolarBody body){
            bool streamed=IsPending(body)&&SolarSurfaceCatalog.TryGetForBake(body,out var d)&&d!=null&&!d.Ready&&!d.LocalTerrain&&!SolarSurfaceCatalog.TryGet(body,out _);
            bool local=IsPendingLocal(body)&&SolarSurfaceCatalog.TryGetForBake(body,out var localDefinition)&&localDefinition!=null&&!localDefinition.Ready&&localDefinition.LocalTerrain&&!SolarSurfaceCatalog.TryGet(body,out _);
            Require(streamed||local,"pending definition unavailable or type whitelist mismatch");
            SolarSurfaceCatalog.TryGetForBake(body,out var source);var copy=new SolarSurfaceDefinition();
            foreach(var property in typeof(SolarSurfaceDefinition).GetProperties()){
                if(!property.CanRead||!property.CanWrite||property.GetIndexParameters().Length!=0)continue;
                object value=property.GetValue(source);if(value is double[] array)value=(double[])array.Clone();property.SetValue(copy,value);
            }
            return copy;
        }
        static string Hash(string path){using(var f=File.OpenRead(path))using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
        static string HashPacks(string directory,SolarSurfaceDefinition definition){
            var sb=new StringBuilder();for(int face=0;face<6;face++)foreach(string name in new[]{definition.HeightPackName(face),definition.AlbedoPackName(face)}){
                string file=Path.Combine(directory,name);Require(File.Exists(file),"pack missing: "+name);sb.Append(name).Append(':').Append(Hash(file)).Append('\n');
            }return sb.ToString();
        }
        static string HashSources(){
            var paths=new[]{"Assets/Omni/Demos/SolarSystem/Runtime/Surface/SolarSurfaceDefinition.cs","Assets/Omni/Demos/SolarSystem/Runtime/Surface/SolarEstimatedSurfaceDefinitions.cs","Assets/Omni/Demos/SolarSystem/Runtime/Surface/SolarProceduralSurfaceDefinitions.cs","Assets/Omni/Demos/SolarSystem/Runtime/Surface/SolarSurfaceController.cs","Assets/Omni/Demos/SolarSystem/Runtime/Surface/SolarSurfaceSwitch.cs","Assets/Omni/Demos/SolarSystem/Runtime/Surface/SolarSurfaceStreaming.cs","Assets/Omni/Demos/SolarSystem/Runtime/Surface/SolarSurfaceVisibility.cs","Assets/Omni/Demos/SolarSystem/Runtime/Presentation/SolarSystemDirector.cs","Assets/Omni/Demos/SolarSystem/Runtime/Surface/SolarSurfacePlayerAcceptance.cs","Assets/Omni/Demos/SolarSystem/Editor/SolarSurfaceOwnedEditorGate.cs"};
            return string.Join("\n",paths.Select(f=>f+":"+Hash(f)));
        }
        public static string Cancel(){if(!string.IsNullOrEmpty(State))Stop("Cancelled","explicit cancellation");return Status();}
        static string Snapshot(){var list=new List<string>();foreach(var t in UnityEngine.Object.FindObjectsByType<Omni.Logical.Transform>(FindObjectsInactive.Include))if(t.gameObject.scene.IsValid()&&t.gameObject.scene.path==ScenePath)list.Add(GlobalObjectId.GetGlobalObjectIdSlow(t)+" "+EditorJsonUtility.ToJson(t));list.Sort(StringComparer.Ordinal);return string.Join("\n",list);}
        static void Save(){if(receipt!=null&&!string.IsNullOrEmpty(output))File.WriteAllText(Path.Combine(output,"progress.json"),JsonUtility.ToJson(receipt,true));}
        static void Resume(){if(receipt!=null)return;output=SessionState.GetString(OutputKey,"");string file=Path.Combine(output,"progress.json");if(File.Exists(file))receipt=JsonUtility.FromJson<Receipt>(File.ReadAllText(file));deadline=EditorApplication.timeSinceStartup+1800;}
        static void Tick(){
            if(string.IsNullOrEmpty(State))return;
            try{
                Resume();if(receipt==null){State="";return;}
                if(State=="exiting"){
                    if(EditorApplication.isPlayingOrWillChangePlaymode){if(EditorApplication.timeSinceStartup>deadline){receipt.status="Unavailable";receipt.error+="; owned Play did not exit";Publish();}return;}
                    RestoreOptions();
                    try{receipt.sourceAfter=HashSources();if(receipt.pending){var afterDefinition=CreatePending((SolarBody)Enum.Parse(typeof(SolarBody),receipt.body));receipt.packAfter=afterDefinition.LocalTerrain?"NotRequired":HashPacks(receipt.packDirectory,afterDefinition);}else if(receipt.packBefore!="NotRequired"){Require(SolarSurfaceCatalog.TryGet((SolarBody)Enum.Parse(typeof(SolarBody),receipt.body),out var readyAfter)&&!readyAfter.LocalTerrain,"published streamed definition unavailable");receipt.packAfter=HashPacks(receipt.packDirectory,readyAfter);}}
                    catch(Exception e){receipt.status="Failed";receipt.error+="; post-run hash unavailable: "+e.Message;}
                    if(receipt.sourceBefore!=receipt.sourceAfter||!receipt.packBefore.Equals("NotRequired",StringComparison.Ordinal)&&receipt.packBefore!=receipt.packAfter){receipt.status="Failed";receipt.error+="; source or pack changed";}
                    if(receipt.pending&&receipt.leaseStatus!="Disposed"){receipt.status="Unavailable";receipt.error+="; pending lease disposal not confirmed";}
                    var scene=SceneManager.GetActiveScene();receipt.dirtyAfter=scene.isDirty;receipt.rawAfter=Snapshot();
                    receipt.restored=SceneManager.sceneCount==1&&scene.path==receipt.scene&&scene.isDirty==receipt.dirtyBefore&&receipt.rawAfter==receipt.rawBefore&&receipt.optionsRestoreConfirmed;
                    if(!receipt.restored){receipt.status="Failed";receipt.error+="; scene/pose/options restoration not confirmed";}Publish();return;
                }
                if(State=="retiring"){
                    if(EditorApplication.isPaused||!EditorApplication.isPlaying||ownerDirector==null||ownerSurface==null||lease==null){receipt.status="Unavailable";receipt.leaseStatus="Unavailable";receipt.error+="; retirement unavailable";BeginExit();return;}
                    if(EditorApplication.timeSinceStartup>deadline){receipt.status="Unavailable";receipt.leaseStatus="Unavailable";receipt.error+="; retirement timeout";BeginExit();return;}
                    if(ownerDirector.LandingBody.HasValue){if(!receipt.releaseRequested){ownerDirector.InjectInput(new SolarSystemInputSnapshot{Release=true});receipt.releaseRequested=true;Save();}return;}
                    var target=(SolarBody)Enum.Parse(typeof(SolarBody),receipt.body);
                    ownerDirector.CameraController.PlaceRelative(target,new Omni.SolarSystem.Ephemeris.Double3(0,0,-20*ownerDirector.Radius(target)),ownerDirector);
                    if(ownerSurface.State==SolarSurfaceState.Far){try{lease.Dispose();lease=null;receipt.leaseStatus="Disposed";}catch(Exception e){receipt.status="Unavailable";receipt.leaseStatus="Unavailable";receipt.error+="; lease disposal failed: "+e.Message;}BeginExit();}return;
                }
                if(EditorApplication.isPaused){Stop("Unavailable","owned Editor Play paused; interrupted without resuming");return;}
                if(EditorApplication.timeSinceStartup>deadline){Stop("Failed","finite timeout");return;}
                if(State=="entering"){
                    if(!EditorApplication.isPlaying)return;
                    var director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();if(director==null||!director.Started||director.Clock==null)return;
                    Require(SceneManager.sceneCount==1&&SceneManager.GetActiveScene().path==receipt.scene,"scene changed during Play");
                    var body=(SolarBody)Enum.Parse(typeof(SolarBody),receipt.body);
                    if(receipt.pending){
                        var surfaces=UnityEngine.Object.FindObjectsByType<SolarSurfaceController>(FindObjectsInactive.Include);Require(surfaces.Length==1&&surfaces[0].State==SolarSurfaceState.Far,"expected one Far controller");
                        ownerDirector=director;ownerSurface=surfaces[0];var def=CreatePending(body);if(!def.LocalTerrain)def.EditorLocation=receipt.packDirectory;
                        lease=ownerSurface.SetEditorValidationDefinition(def);receipt.leaseStatus="Installed";Save();
                    }
                    host=SolarSurfacePlayerAcceptance.StartEditorValidation(body,Path.Combine(output,"acceptance"));State="running";receipt.phase=State;Save();return;
                }
                if(State=="running"){
                    Require(EditorApplication.isPlaying&&SceneManager.sceneCount==1&&SceneManager.GetActiveScene().path==receipt.scene,"owned Play or scene lost");
                    if(host==null){var candidates=UnityEngine.Object.FindObjectsByType<SolarSurfacePlayerAcceptance>(FindObjectsInactive.Include);Require(candidates.Length==1&&candidates[0].gameObject.name=="SolarSurfaceEditorValidation","owned host lost");host=candidates[0];}
                    if(host.EditorValidationCompleted){receipt.acceptancePassed=host.EditorValidationPassed;Stop(receipt.acceptancePassed?"Passed":"Failed",receipt.acceptancePassed?"":"acceptance or settings restore failed");}
                }
            }catch(Exception e){if(State=="retiring"){receipt.status="Unavailable";receipt.leaseStatus="Unavailable";receipt.error+="; retirement exception: "+e;BeginExit();}else{Stop("Failed",e.ToString());}}
        }
        static void Stop(string status,string reason){
            if(string.IsNullOrEmpty(State)||State=="exiting"||State=="retiring")return;receipt.status=status;receipt.error=reason;
            if(host!=null){try{if(!host.CancelEditorValidation()){receipt.status="Failed";receipt.error+="; settings restore not confirmed";}UnityEngine.Object.Destroy(host.gameObject);}catch(Exception e){receipt.status="Failed";receipt.error+="; host cleanup failed: "+e.Message;}host=null;}
            if(receipt.pending&&lease!=null&&EditorApplication.isPlaying&&!EditorApplication.isPaused&&ownerDirector!=null&&ownerSurface!=null){State="retiring";receipt.phase=State;deadline=EditorApplication.timeSinceStartup+30;Save();return;}
            if(receipt.pending&&receipt.leaseStatus!="Disposed"){receipt.status="Unavailable";receipt.leaseStatus="Unavailable";receipt.error+="; lease disposal not confirmed";}
            BeginExit();
        }
        static void BeginExit(){State="exiting";receipt.phase=State;deadline=EditorApplication.timeSinceStartup+240;Save();if(EditorApplication.isPlayingOrWillChangePlaymode)EditorApplication.isPlaying=false;}
        static void RestoreOptions(){
            bool sameEnabled=EditorSettings.enterPlayModeOptionsEnabled==receipt.optionsEnabled;
            int current=(int)EditorSettings.enterPlayModeOptions;
            if(receipt.changedSceneReload&&sameEnabled&&current==receipt.optionsDuring)EditorSettings.enterPlayModeOptions=(EnterPlayModeOptions)receipt.options;
            receipt.optionsRestoreConfirmed=EditorSettings.enterPlayModeOptionsEnabled==receipt.optionsEnabled&&(int)EditorSettings.enterPlayModeOptions==receipt.options;
            if(!receipt.optionsRestoreConfirmed){receipt.status="Failed";receipt.error+="; Play options changed externally; not overwritten";}
        }
        static void Publish(){if(!receipt.optionsRestoreConfirmed)RestoreOptions();receipt.ended=DateTime.UtcNow.ToString("O");File.WriteAllText(Path.Combine(output,"result.json"),JsonUtility.ToJson(receipt,true));State="";SessionState.EraseString(OutputKey);receipt=null;}
        static void OnQuit(){if(receipt!=null&&!string.IsNullOrEmpty(State)){receipt.status="Unavailable";receipt.error="Editor quit before owned Play cleanup";RestoreOptions();Save();}}
    }
}
