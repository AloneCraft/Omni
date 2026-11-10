using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Omni.SolarSystem.Candidate;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VirtualGeometry.World;
using Debug=UnityEngine.Debug;

namespace Omni.SolarSystem.Editor{
    /// <summary>SolarSystem の既存 Controller を所有 Play 内で検証する Editor 専用 host。</summary>
    [InitializeOnLoad]
    public static partial class SolarEuropaRenderGate{
        const string Root="TestResults/ChatConsolidation/20261026-163640/Execution02";
        const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        const string StateKey="SolarEuropaRenderGate.State",OutputKey="SolarEuropaRenderGate.Output";
        static Result result;static string output;static double deadline;static IDisposable lease;static Runner runner;
        static SolarSystemDirector director;static SolarSurfaceController surface;static SolarSystemShading shading;
        static Double3 direction,forward,up;static int stable;
        [Serializable] sealed class Result{
            public GateMode gateMode;public LandingEvidence landing;
            public string status="Running",phase="entering",error="",startedUtc,endedUtc,project,scene,rawBefore,rawAfter;
            public string session="Unrun",ground="Unrun",pixels="Unrun",lodSeams="Unrun",shadow="Unrun",albedo="Unrun",cleanup="Unrun";
            public string graphics,location,levels,shader,selectedKeys;public bool readyFlag,sceneDirtyBefore,sceneDirtyAfter;
            public bool playOptionsEnabledBefore,changedSceneReload,playOptionsRestoreConfirmed;
            public int playOptionsBefore,playOptionsDuring;
            public string editorSettingsBeforeSha,editorSettingsAfterSha;
            public string cameraId;public int editorPid,frame,drawn,notReady,pending,inFlight,terrainLayer,differencePixels;
            public double groundRadius,altitude,clockBeforeEpoch;public Vector4 sunUsedForDayLocation;public string inputAuditSha,packSha;
        }
        static SolarEuropaRenderGate(){EditorApplication.update+=Tick;EditorApplication.quitting+=OnQuit;}
        static string State{get=>SessionState.GetString(StateKey,"");set=>SessionState.SetString(StateKey,value);}
        public static string Status()=>string.IsNullOrEmpty(State)?"idle":State+" "+SessionState.GetString(OutputKey,"");
        /// <summary>新しい run と所有 Editor PID を確認して所有 Play を開始する。</summary>
        public static string Start(string runId,int expectedPid,GateMode mode=GateMode.Render){
            Require(mode==GateMode.Render||mode==GateMode.LandingContact,"unsupported gate mode");
            Require(string.IsNullOrEmpty(State),"gate already active");
            Require(Regex.IsMatch(runId??"","^[A-Za-z0-9-]{1,64}$"),"invalid run id");
            Require(Process.GetCurrentProcess().Id==expectedPid,"Editor PID mismatch");
            Require(!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating,"Editor is not idle");
            string project=Path.GetFullPath(Path.GetDirectoryName(Application.dataPath));
            Require(string.Equals(project,@"G:\Unity\6.6\Omni",StringComparison.OrdinalIgnoreCase),"unexpected project");
            Scene scene=SceneManager.GetActiveScene();Require(SceneManager.sceneCount==1&&scene.path==ScenePath&&!scene.isDirty,"expected one clean SolarSystem scene");
            Require(!SolarSurfaceCatalog.TryGetForBake(SolarBody.Europa,out _),"Europa already in production catalog");
            output=Path.Combine(project,Root,mode==GateMode.Render?"EuropaRenderGateCandidate":"EuropaLandingCandidate","runs",runId);
            Require(!Directory.Exists(output)&&!File.Exists(output),"run already exists");Directory.CreateDirectory(output);
            result=new Result{gateMode=mode,project=project,scene=scene.path,editorPid=expectedPid,startedUtc=DateTime.UtcNow.ToString("O"),sceneDirtyBefore=scene.isDirty,rawBefore=RawSnapshot(),graphics=SystemInfo.graphicsDeviceType.ToString()};
            result.playOptionsEnabledBefore=EditorSettings.enterPlayModeOptionsEnabled;
            result.playOptionsBefore=(int)EditorSettings.enterPlayModeOptions;
            result.playOptionsDuring=result.playOptionsBefore&~(int)EnterPlayModeOptions.DisableSceneReload;
            result.changedSceneReload=result.playOptionsEnabledBefore&&result.playOptionsBefore!=result.playOptionsDuring;
            string settings=Path.Combine(project,"ProjectSettings/EditorSettings.asset");
            File.Copy(settings,Path.Combine(output,"EditorSettings-before.asset"),false);
            result.editorSettingsBeforeSha=Hash(settings);
            File.WriteAllText(Path.Combine(output,"raw-before.txt"),result.rawBefore);
            result.inputAuditSha=Hash(Path.Combine(project,Root,"SolarGroundAdapter/prepared-01/adapter-result.json"));
            Require(result.inputAuditSha=="aea981f807d84d01af91368585c1a58299a5c2b280816d5d519dc770eca5942a","audit hash mismatch");
            result.packSha=HashTree(Path.Combine(project,Root,"SolarEuropaFullGate/full-bake-01/Europa"));
            PrepareLandingInputs();Save();SessionState.SetString(OutputKey,output);State="entering";deadline=EditorApplication.timeSinceStartup+240;
            try{
                if(result.changedSceneReload){EditorSettings.enterPlayModeOptions=(EnterPlayModeOptions)result.playOptionsDuring;}
                Require(!EditorSettings.enterPlayModeOptionsEnabled||(EditorSettings.enterPlayModeOptions&EnterPlayModeOptions.DisableSceneReload)==0,"owned scene reload option was not applied");
                EditorApplication.isPlaying=true;return "started "+output;
            }catch{
                RestoreOwnedPlayOptions();Save();State="";SessionState.EraseString(OutputKey);throw;
            }
        }
        /// <summary>所有 run だけを取消し、Play の終了まで status で追跡する。</summary>
        public static string Cancel(){if(!string.IsNullOrEmpty(State)){Stop("Cancelled","explicit cancellation");}return Status();}
        static void Require(bool condition,string message){if(!condition){throw new InvalidOperationException(message);}}
        static string Hash(string path){using(var f=File.OpenRead(path))using(var h=SHA256.Create()){return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}}
        static string HashTree(string path){var b=new StringBuilder();foreach(string f in Directory.GetFiles(path,"*.otp").OrderBy(x=>x,StringComparer.Ordinal)){b.Append(Path.GetFileName(f)).Append(':').Append(Hash(f)).Append('\n');}return b.ToString();}
        static string RawSnapshot(){
            var values=new List<string>();foreach(var t in UnityEngine.Object.FindObjectsByType<Omni.Logical.Transform>(FindObjectsInactive.Include)){
                if(!t.gameObject.scene.IsValid()||t.gameObject.scene.path!=ScenePath){continue;}
                values.Add(GlobalObjectId.GetGlobalObjectIdSlow(t)+" "+EditorJsonUtility.ToJson(t));
            }values.Sort(StringComparer.Ordinal);return string.Join("\n",values);
        }
        static void Save(){if(result==null||string.IsNullOrEmpty(output)){return;}File.WriteAllText(Path.Combine(output,"progress.json"),JsonUtility.ToJson(result,true));}
        static void Resume(){
            if(result!=null){return;}output=SessionState.GetString(OutputKey,"");if(string.IsNullOrEmpty(output)){return;}
            string f=Path.Combine(output,"progress.json");if(File.Exists(f)){result=JsonUtility.FromJson<Result>(File.ReadAllText(f));}
            deadline=EditorApplication.timeSinceStartup+240;
        }
        static void Tick(){
            if(string.IsNullOrEmpty(State)){return;}Resume();if(result==null){State="";return;}
            try{
                if(State=="exiting"){
                    if(EditorApplication.isPlayingOrWillChangePlaymode){if(EditorApplication.timeSinceStartup>deadline){result.cleanup="Unavailable";result.error+="; Play did not exit";Publish();}return;}
                    Scene scene=SceneManager.GetActiveScene();result.sceneDirtyAfter=scene.isDirty;result.rawAfter=RawSnapshot();File.WriteAllText(Path.Combine(output,"raw-after.txt"),result.rawAfter);
                    bool same=SceneManager.sceneCount==1&&scene.path==result.scene&&scene.isDirty==result.sceneDirtyBefore&&result.rawBefore==result.rawAfter;
                    if(result.cleanup!="Unavailable"){result.cleanup=same?"Passed":"Failed";}if(!same){result.status="Failed";result.error+="; scene or raw pose changed";}Publish();return;
                }
                if(State=="retire"){
                    if(!EditorApplication.isPlaying||director==null||surface==null){result.cleanup="Unavailable";result.error+="; owner lost before lease disposal";BeginExit();return;}
                    if(EditorApplication.timeSinceStartup>deadline){result.cleanup="Unavailable";result.error+="; lease did not retire before deadline";BeginExit();return;}
                    if(!PrepareLandingRetire()){return;}
                    director.CameraController.PlaceRelative(SolarBody.Europa,new Double3(0,0,-20*director.Radius(SolarBody.Europa)),director);
                    if(surface.State==SolarSurfaceState.Far){lease.Dispose();lease=null;BeginExit();}return;
                }
                if(EditorApplication.timeSinceStartup>deadline){Stop("Failed","phase timeout: "+State);return;}
                if(State=="entering"){
                    if(!EditorApplication.isPlaying){return;}
                    director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();surface=UnityEngine.Object.FindAnyObjectByType<SolarSurfaceController>();shading=UnityEngine.Object.FindAnyObjectByType<SolarSystemShading>();
                    if(director==null||surface==null||shading==null||!director.Started||director.Clock==null||director.Simulation==null){return;}
                    Require(UnityEngine.Object.FindObjectsByType<SolarSurfaceController>(FindObjectsInactive.Include).Length==1&&UnityEngine.Object.FindObjectsByType<SolarSystemDirector>(FindObjectsInactive.Include).Length==1,"ambiguous scene objects");
                    Require(surface.State==SolarSurfaceState.Far&&surface.Failure==null,"controller not clean and Far");
                    Require(SolarSystemDirector.FindArgumentValue(SolarSurfaceStreaming.ContentArgument,Environment.GetCommandLineArgs(),Application.absoluteURL)==null&&SolarSystemDirector.FindArgumentValue(SolarSurfaceStreaming.LocationArgument,Environment.GetCommandLineArgs(),Application.absoluteURL)==null,"content or surface override is active");
                    var def=SolarEuropaPendingDefinition.Create(8901,.5f,.29761771231987083,5,4);def.EditorLocation=Path.Combine(result.project,Root,"SolarEuropaFullGate/full-bake-01/Europa");
                    result.readyFlag=def.Ready;lease=surface.SetEditorValidationDefinition(def);director.InputSuppressed=true;result.clockBeforeEpoch=director.Clock.TtSeconds;director.SetEpoch(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));director.Clock.SetPaused(true);shading.Apply();
                    Vector4 sun=shading.Data.Sun[(int)SolarBody.Europa];result.sunUsedForDayLocation=sun;var light=new Double3(sun.x,sun.y,sun.z).Normalized;var side=Double3.Cross(light,new Double3(0,1,0));if(side.Length<1e-6){side=new Double3(1,0,0);}side=side.Normalized;
                    double tilt=55*Math.PI/180;direction=(light*Math.Cos(tilt)+Double3.Cross(side,light).Normalized*Math.Sin(tilt)).Normalized;
                    Double3 east=Double3.Cross(new Double3(0,1,0),direction);if(east.Length<1e-6){east=new Double3(1,0,0);}east=east.Normalized;
                    double pitch=25*Math.PI/180;forward=(east*Math.Cos(pitch)-direction*Math.Sin(pitch)).Normalized;up=(direction*Math.Cos(pitch)+east*Math.Sin(pitch)).Normalized;
                    State="settle";result.phase=State;deadline=EditorApplication.timeSinceStartup+240;Save();return;
                }
                if(State=="settle"){
                    Require(EditorApplication.isPlaying&&director!=null&&surface!=null,"Play ownership lost");
                    director.CameraController.PlaceOnSurface(SolarBody.Europa,direction,500,forward,up,director);
                    var t=surface.Terrain;bool valid=surface.State==SolarSurfaceState.Near&&surface.ActiveBody==SolarBody.Europa&&surface.Failure==null&&t!=null&&surface.NavigationReady&&surface.Settled&&t.LastDrawnCells>0&&t.LastNotReadyCells==0&&t.PendingGeneration==0&&t.CellsInFlight==0;
                    stable=valid?stable+1:0;if(stable<10){return;}
                    result.location=surface.Streaming?.Location;Require(surface.Streaming!=null&&!surface.Streaming.IsHttp&&string.Equals(Path.GetFullPath(result.location).TrimEnd('\\','/'),Path.GetFullPath(Path.Combine(result.project,Root,"SolarEuropaFullGate/full-bake-01/Europa")).TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase),"unexpected session location");result.session="Passed";result.cameraId=director.RenderCamera.GetEntityId().ToString();result.frame=Time.frameCount;result.drawn=t.LastDrawnCells;result.notReady=t.LastNotReadyCells;result.pending=t.PendingGeneration;result.inFlight=t.CellsInFlight;result.levels=t.DescribeSelectedLevels();result.selectedKeys=string.Join(";",t.LastSelected.Select(k=>k.ToString()));result.shader=t.Material!=null&&t.Material.shader!=null?t.Material.shader.name:"";
                    bool ok=surface.TryGroundRadius(SolarBody.Europa,direction,out double radius);result.groundRadius=radius;result.ground=ok&&!double.IsNaN(radius)&&!double.IsInfinity(radius)?"Observed":"Failed";
                    Double3 offset=SolarSystemMath.Difference(director.CameraController.Position,director.Position(SolarBody.Europa));result.altitude=director.CameraController.AltitudeAbove(SolarBody.Europa,offset,director);
                    if(IsLandingMode){BeginLandingContact();return;}
                    runner=new Runner();State="capture";result.phase=State;deadline=EditorApplication.timeSinceStartup+10;Save();runner.Coroutine=surface.StartCoroutine(runner.Guard());return;
                }
                if(State=="landing"){TickLandingContact();return;}
                if(State=="capture"){if(!EditorApplication.isPlaying||runner==null||surface==null||!surface.isActiveAndEnabled){Stop("Unavailable","capture host lost");}return;}
            }catch(Exception e){Stop("Failed",e.ToString());}
        }
        internal sealed class Runner{
            public Coroutine Coroutine;public bool stopRequested;public string stopStatus,stopReason;
            public IEnumerator Guard(){
                IEnumerator work=Capture();
                while(true){
                    bool more=false;object current=null;Exception failure=null;
                    try{more=work.MoveNext();if(more){current=work.Current;}}catch(Exception e){failure=e;}
                    if(failure!=null){(work as IDisposable)?.Dispose();Coroutine=null;Stop("Failed",failure.ToString());yield break;}
                    if(!more){(work as IDisposable)?.Dispose();Coroutine=null;Stop(stopRequested?stopStatus:(result.ground=="Observed"&&result.pixels=="Observed"?"Partial":"Failed"),stopRequested?stopReason:"LOD, albedo and shadow remain unrun; pixel identification needs review");yield break;}
                    yield return current;
                }
            }
            public IEnumerator Capture(){
                var camera=director.RenderCamera;var terrain=surface.Terrain;int previousLayer=terrain.gameObject.layer,previousMask=camera.cullingMask;RenderTexture old=camera.targetTexture;RenderTexture target=null,background=null;
                try{
                    int layer=UnusedLayer();Require(layer>=0,"no isolated layer available");Require((previousMask&(1<<previousLayer))!=0,"original terrain layer is culled");foreach(Light l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude)){Require((l.cullingMask&(1<<layer))!=0,"light excludes isolated layer");}
                    double limit=Time.realtimeSinceStartupAsDouble+10;yield return new WaitForEndOfFrame();Require(Time.realtimeSinceStartupAsDouble<limit,"EOF deadline");
                    result.terrainLayer=layer;terrain.gameObject.layer=layer;camera.cullingMask=previousMask|(1<<layer);
                    target=new RenderTexture(1280,720,24,RenderTextureFormat.ARGB32){name="Europa gate on"};target.Create();
                    background=new RenderTexture(1280,720,24,RenderTextureFormat.ARGB32){name="Europa gate off"};background.Create();
                    int observedRender=0;
                    void OnObservedRender(ScriptableRenderContext context,Camera rendered){if(rendered==camera){ObserveLighting("end-"+(++observedRender),camera);}}
                    RenderPipelineManager.endCameraRendering+=OnObservedRender;
                    try{
                        camera.targetTexture=target;ObserveLighting("pre-on",camera);camera.Render();ObserveLighting("post-on",camera);
                        camera.cullingMask&=~(1<<layer);camera.targetTexture=background;ObserveLighting("pre-off",camera);camera.Render();ObserveLighting("post-off",camera);
                    }finally{RenderPipelineManager.endCameraRendering-=OnObservedRender;}
                    Require(!stopRequested&&Time.realtimeSinceStartupAsDouble<limit,"capture timeout");
                    Color32[] a=ReadPixels(target),b=ReadPixels(background);Require(Time.realtimeSinceStartupAsDouble<limit,"capture exceeded deadline");
                    var mask=new Color32[a.Length];int changed=0;for(int i=0;i<a.Length;i++){int delta=Math.Abs(a[i].r-b[i].r)+Math.Abs(a[i].g-b[i].g)+Math.Abs(a[i].b-b[i].b);bool different=delta>=12;if(different){changed++;}mask[i]=different?new Color32(255,255,255,255):new Color32(0,0,0,255);}
                    WritePng("on.png",a);WritePng("off.png",b);WritePng("mask.png",mask);result.differencePixels=changed;result.pixels=changed>0?"Observed":"Failed";
                }finally{camera.targetTexture=old;camera.cullingMask=previousMask;terrain.gameObject.layer=previousLayer;if(target!=null){target.Release();UnityEngine.Object.Destroy(target);}if(background!=null){background.Release();UnityEngine.Object.Destroy(background);}}
            }
            static Color32[] ReadPixels(RenderTexture target){
                RenderTexture previous=RenderTexture.active;var image=new Texture2D(1280,720,TextureFormat.RGBA32,false);
                try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1280,720),0,0);image.Apply();return image.GetPixels32();}
                finally{RenderTexture.active=previous;UnityEngine.Object.Destroy(image);}
            }
            static int UnusedLayer(){var used=new bool[32];foreach(GameObject g in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include)){if(g.scene.IsValid()){used[g.layer]=true;}}for(int i=8;i<32;i++){if(!used[i]){return i;}}return -1;}
            static void WritePng(string name,Color32[] pixels){var image=new Texture2D(1280,720,TextureFormat.RGBA32,false);try{image.SetPixels32(pixels);image.Apply();File.WriteAllBytes(Path.Combine(output,name),image.EncodeToPNG());}finally{UnityEngine.Object.Destroy(image);}}
        }
// コンパイル前候補。SolarEuropaRenderGate class内へ挿入するhunk。Unity/共有sourceへ未適用。
// 状態を書き換えず、既存2回のCamera.Renderの前後とendCameraRenderingだけを読む。
[Serializable] sealed class LightingObservation{
    public string label,error,camera,lightingTarget,forcedTarget,activePreset,clock,exposureState,stackSource;
    public string renderer,pipeline,features,material,shader,tileWrites,tileTexture,actualTerrainNormals="Unavailable:MetadataOnlyNoGpuNormalReadback";
    public string colorSpace,targetFormat,tonemapping,ssaoVolume;public bool paused,shadingValid,renderPostProcessing,allowHdr,targetSrgb,octNormalKeyword;
    public int frame,lastSelectFrame,selectedCells,drawn,notReady,pending,inFlight,tileCount,tileCapacity,shadingInstances,bodyIndex;
    public long exactTiles,ancestorTiles,missingTiles,tileUploads,tileRejected;
    public float currentEv,targetEv,effectiveEv,europaExpectedEv,shadingValidGlobal,shadowsOff;
    public bool effectiveEvAvailable,effectiveEvOverride,effectiveColorAdjustmentsActive;
    public Vector4 sunCpu,sunGlobal,sunWorldGlobal,bodyProperty,baseColor,actualLocalDirection,requestedLocalDirection;
    public Vector4[] occludersGlobal;
    public double cameraRadius,sphericalSunCosine,cpuVisibility,globalVisibility;
    public double[] localGroundPoint;
}
static void ObserveLighting(string label,Camera camera){
    var o=new LightingObservation{label=label,frame=Time.frameCount,camera=camera.GetEntityId().ToString(),paused=EditorApplication.isPaused};
    try{
        int index=(int)SolarBody.Europa;o.bodyIndex=index;o.clock=director.Clock.TtSeconds.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        o.lightingTarget=director.Lighting.Target.ToString();o.forcedTarget=director.Lighting.ForcedTarget?.ToString()??"null";
        o.activePreset=director.ActivePreset!=null?director.ActivePreset.Id:"null";
        o.shadingValid=shading.Valid;o.shadingInstances=UnityEngine.Object.FindObjectsByType<SolarSystemShading>(FindObjectsInactive.Exclude).Length;
        o.sunCpu=shading.Data.Sun[index];o.shadingValidGlobal=Shader.GetGlobalFloat("_SolarShadingValid");o.shadowsOff=Shader.GetGlobalFloat("_SolarShadowsOff");
        var suns=Shader.GetGlobalVectorArray("_SolarSun");var worlds=Shader.GetGlobalVectorArray("_SolarSunWorld");var occ=Shader.GetGlobalVectorArray("_SolarOcc");
        if(suns.Length<=index||worlds.Length<=index||occ.Length<(index+1)*SolarShadingData.OccludersPerBody){throw new InvalidOperationException("Solar shader global arrays unavailable");}
        o.sunGlobal=suns[index];o.sunWorldGlobal=worlds[index];o.occludersGlobal=occ.Skip(index*SolarShadingData.OccludersPerBody).Take(SolarShadingData.OccludersPerBody).ToArray();
        Double3 offset=SolarSystemMath.Difference(director.CameraController.Position,director.Position(SolarBody.Europa));
        Double3 local=director.Simulation.Frame.UnityRotation(SolarBody.Europa).Transposed*offset.Normalized;o.cameraRadius=offset.Length;
        o.actualLocalDirection=new Vector4((float)local.X,(float)local.Y,(float)local.Z,0);
        o.requestedLocalDirection=new Vector4((float)direction.X,(float)direction.Y,(float)direction.Z,0);
        Double3 point=local*result.groundRadius;o.localGroundPoint=new[]{point.X,point.Y,point.Z};
        o.sphericalSunCosine=local.X*o.sunGlobal.x+local.Y*o.sunGlobal.y+local.Z*o.sunGlobal.z;
        o.cpuVisibility=SolarShadingModel.SunVisibility(shading.Data,SolarBody.Europa,point);
        var globals=new SolarShadingData();Array.Copy(suns,globals.Sun,Math.Min(suns.Length,globals.Sun.Length));Array.Copy(worlds,globals.SunWorld,Math.Min(worlds.Length,globals.SunWorld.Length));Array.Copy(occ,globals.Occluders,Math.Min(occ.Length,globals.Occluders.Length));
        o.globalVisibility=o.shadowsOff>.5f?1:SolarShadingModel.SunVisibility(globals,SolarBody.Europa,point);
        o.europaExpectedEv=SolarSystemExposure.EvFor(o.sunGlobal.w,(float)surface.MeanAlbedo(SolarBody.Europa),(float)o.globalVisibility);
        var exposures=UnityEngine.Object.FindObjectsByType<SolarSystemExposure>(FindObjectsInactive.Exclude);
        o.exposureState="instances="+exposures.Length;if(exposures.Length==1){o.currentEv=exposures[0].CurrentEv;o.targetEv=exposures[0].TargetEv;}
        camera.TryGetComponent(out UnityEngine.Rendering.Universal.UniversalAdditionalCameraData additional);
        o.renderPostProcessing=additional!=null&&additional.renderPostProcessing;o.allowHdr=camera.allowHDR;
        // 実cameraのendCameraRendering時点だけをeffective volumeの根拠にする。pre snapshotは参考値。
        var stack=additional!=null&&additional.volumeStack!=null?additional.volumeStack:VolumeManager.instance.stack;
        o.stackSource=additional!=null&&additional.volumeStack!=null?"camera.volumeStack":"VolumeManager.stack-at-observation";
        var adjustments=stack?.GetComponent<UnityEngine.Rendering.Universal.ColorAdjustments>();
        o.effectiveEvAvailable=adjustments!=null;if(adjustments!=null){o.effectiveEv=adjustments.postExposure.value;o.effectiveEvOverride=adjustments.postExposure.overrideState;o.effectiveColorAdjustmentsActive=adjustments.active;}
        var tone=stack?.GetComponent<UnityEngine.Rendering.Universal.Tonemapping>();o.tonemapping=tone!=null?tone.mode.value+" active="+tone.active+" override="+tone.mode.overrideState:"Unavailable";
        var aoType=typeof(UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusionVolumeOverride");
        var aoVolume=aoType!=null?stack?.GetComponent(aoType):null;o.ssaoVolume=aoVolume!=null?JsonUtility.ToJson(aoVolume):"Unavailable:NoModernAoVolumeTypeOrStackComponent";
        o.colorSpace=QualitySettings.activeColorSpace.ToString();o.targetFormat=camera.targetTexture!=null?camera.targetTexture.graphicsFormat.ToString():"backbuffer";o.targetSrgb=camera.targetTexture!=null&&camera.targetTexture.sRGB;
        o.pipeline=GraphicsSettings.currentRenderPipeline!=null?GraphicsSettings.currentRenderPipeline.name:"null";
        var selected=additional!=null?additional.scriptableRenderer:UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset?.GetRenderer(-1);
        o.renderer=selected?.GetType().FullName;
        var property=typeof(UnityEngine.Rendering.Universal.ScriptableRenderer).GetProperty("rendererFeatures",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        var featureList=selected!=null?property?.GetValue(selected) as List<UnityEngine.Rendering.Universal.ScriptableRendererFeature>:null;
        o.features=featureList!=null?string.Join("\n",featureList.Where(f=>f!=null).Select(f=>f.GetType().FullName+" active="+f.isActive+" "+EditorJsonUtility.ToJson(f))):"Unavailable";
        o.octNormalKeyword=Shader.IsKeywordEnabled("_GBUFFER_NORMALS_OCT");
        var t=surface.Terrain;o.lastSelectFrame=t.LastSelectFrame;o.selectedCells=t.LastSelected.Count;o.drawn=t.LastDrawnCells;o.notReady=t.LastNotReadyCells;o.pending=t.PendingGeneration;o.inFlight=t.CellsInFlight;
        var m=t.Material;o.material=m!=null?m.name:"null";o.shader=m!=null?m.shader.name+" "+AssetDatabase.GetAssetPath(m.shader):"null";
        if(m!=null){o.bodyProperty=m.GetVector("_SolarBody");o.baseColor=m.GetColor("_BaseColor");o.tileTexture="Unavailable:ReadFromCellTileCacheBelow";}
        var tiles=t.CellProperties as VirtualGeometry.Streaming.StreamedCellTileSource;
        if(tiles!=null){var texture=tiles.Cache.Texture;o.tileTexture=texture!=null?texture.name+" "+texture.graphicsFormat:"null";o.exactTiles=tiles.ExactTiles;o.ancestorTiles=tiles.AncestorTiles;o.missingTiles=tiles.MissingTiles;o.tileCount=tiles.Cache.Count;o.tileCapacity=tiles.Cache.Capacity;o.tileUploads=tiles.Cache.Uploads;o.tileRejected=tiles.Cache.Rejected;
            o.tileWrites=string.Join("\n",t.LastSelected.Take(32).Select(key=>key+" "+(tiles.LastWrites.TryGetValue(key,out string value)?value:"Unavailable:no LastWrites entry")));}
        else{o.tileWrites="Unavailable:UnexpectedCellPropertySource";}
    }catch(Exception e){o.error=e.ToString();}
    File.WriteAllText(Path.Combine(output,"lighting-"+label+".json"),JsonUtility.ToJson(o,true));
}

        static void Stop(string status,string reason){
            if(string.IsNullOrEmpty(State)||State=="exiting"||State=="retire"){return;}OnLandingStop(status,reason);result.status=status;result.error=reason;result.phase="cleanup";
            // Play 自体の破棄がセッションと lease を解除する。既存 Play は開始時に拒否している。
            if(runner!=null){if(runner.Coroutine!=null&&surface!=null){surface.StopCoroutine(runner.Coroutine);}runner=null;}
            if(lease!=null&&EditorApplication.isPlaying&&director!=null&&surface!=null){State="retire";deadline=EditorApplication.timeSinceStartup+30;Save();return;}
            if(lease!=null){result.cleanup="Unavailable";result.error+="; lease disposal not confirmed";}
            BeginExit();
        }
        static void BeginExit(){
            State="exiting";deadline=EditorApplication.timeSinceStartup+240;Save();if(EditorApplication.isPlayingOrWillChangePlaymode){EditorApplication.isPlaying=false;}
        }
        static void RestoreOwnedPlayOptions(){
            // Restore only the exact options installed by this owned run. Preserve external changes.
            bool enabledSame=EditorSettings.enterPlayModeOptionsEnabled==result.playOptionsEnabledBefore;
            int current=(int)EditorSettings.enterPlayModeOptions;
            if(result.changedSceneReload&&enabledSame&&current==result.playOptionsDuring){EditorSettings.enterPlayModeOptions=(EnterPlayModeOptions)result.playOptionsBefore;}
            result.playOptionsRestoreConfirmed=EditorSettings.enterPlayModeOptionsEnabled==result.playOptionsEnabledBefore&&(int)EditorSettings.enterPlayModeOptions==result.playOptionsBefore;
            result.editorSettingsAfterSha=Hash(Path.Combine(result.project,"ProjectSettings/EditorSettings.asset"));
            if(!result.playOptionsRestoreConfirmed){result.cleanup="Unavailable";result.status="Failed";result.error+="; owned Play options were changed externally; not overwritten";}
        }
        static void Publish(){RestoreOwnedPlayOptions();FinalizeLandingReceipt();result.endedUtc=DateTime.UtcNow.ToString("O");string temp=Path.Combine(output,"result.pending.json"),final=Path.Combine(output,"result.json");File.WriteAllText(temp,JsonUtility.ToJson(result,true));File.Move(temp,final);State="";SessionState.EraseString(OutputKey);result=null;}
        static void OnQuit(){if(!string.IsNullOrEmpty(State)&&result!=null){result.status="Unavailable";result.cleanup="Unavailable";result.error="Editor quit before cleanup receipt";landingOracle?.Dispose();landingOracle=null;RestoreOwnedPlayOptions();Save();}}
    }
}
