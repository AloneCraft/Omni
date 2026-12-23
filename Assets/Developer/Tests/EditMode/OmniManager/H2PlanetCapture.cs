using System;
using System.IO;
using System.Linq;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    public static partial class H2SampleCapture
    {
        const string JourneyPath="Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity";
        const string MoonPath="Assets/Omni/Demos/Moon/Moon.unity";
        static readonly bool MoonRun=Environment.GetCommandLineArgs().Contains("-moonSix");
        const string SolarPath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        static readonly bool SaturnRun=Environment.GetCommandLineArgs().Contains("-saturnSix");
        static string PlanetName=>SaturnRun ? "Saturn" : MoonRun ? "Moon" : "EarthToMoon";
        static string PlanetPath=>SaturnRun ? SolarPath : MoonRun ? MoonPath : JourneyPath;
        static MeshRenderer ring;
        static RadialSceneBatchBackendMode? originalMode;
        static string lastPose;
        static Behaviour tour;
        static string lastLevels;
        static System.Reflection.MethodInfo readTerrain;
        static System.Collections.Generic.IEnumerator<bool> captures;
        static int deepest;
        const string JourneyKey="Omni.H2.Journey";
        const string ExitKey=JourneyKey+".Exit";
        static readonly string[] PlanetModes={"standard16","standard24","standard","d16","d24","d32"};
        static int stable, lastCells, lastFrame=-1;
        static double deadline, nextStatus;
        static RenderTexture warmTarget;
        static Camera view;
        static Behaviour globe, atmosphere, terrain;
        static string pipelinePath;
        static IDisposable registration;

        static void BeginJourney(string root)
        {
            if (!Application.isBatchMode || EditorApplication.isPlaying) throw new InvalidOperationException("Dedicated batch editor required");
            if (SaturnRun) EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            else EditorSceneManager.OpenScene(PlanetPath,OpenSceneMode.Single);
            Directory.CreateDirectory(root+"/"+PlanetName+"/matched");
            SessionState.SetString(JourneyKey,root);
            ResumeJourney();
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void ResumeJourney()
        {
            if (Application.isBatchMode && SessionState.GetInt(ExitKey,-1)>=0)
            {
                EditorApplication.update+=ExitAfterPlay;
                return;
            }
            if (!Application.isBatchMode || SessionState.GetString(JourneyKey,"")=="") return;
            deadline=EditorApplication.timeSinceStartup+240;
            EditorApplication.update-=JourneyTick;
            EditorApplication.update+=JourneyTick;
        }

        static string LogicalPose(Camera camera)
        {
            if (!camera.GetComponent<Omni.Logical.Transform>().TryGetWorld(out var position,out var rotation,out var scale))
                throw new InvalidOperationException(PlanetName+" logical camera pose unavailable");
            string Distance(Omni.Logical.IntRaw n)=>$"{n.Limb2:X16}{n.Limb1:X16}{n.Limb0:X16}";
            string Angle(Omni.Logical.IntRaw128 n)=>$"{n.Limb1:X16}{n.Limb0:X16}";
            var p=position.Value;
            return string.Join("/",Distance(p.X.Raw),Distance(p.Y.Raw),Distance(p.Z.Raw),Distance(scale.Raw),
                Angle(rotation.X.Raw),Angle(rotation.Y.Raw),Angle(rotation.Z.Raw),Angle(rotation.W.Raw));
        }

        static object Property(object value,string key)=>value.GetType().GetProperty(key).GetValue(value);

        static int FindUnusedLayer(UnityEngine.SceneManagement.Scene scene)
        {
            int occupied=0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<UnityEngine.Transform>(true))
                    occupied|=1<<t.gameObject.layer;
            for (int layer=31;layer>=8;layer--)
                if ((occupied & (1<<layer))==0) return layer;
            throw new InvalidOperationException("No unused layer for planet control capture");
        }

        // A missing local pack otherwise looks like a camera that never selects a cell.
        static void CheckMoonPacks()
        {
            var streaming=Property(globe,"Streaming");
            if ((bool)Property(streaming,"IsHttp")) return;
            string folder=(string)Property(streaming,"Location");
            var definition=streaming.GetType().Assembly.GetType("Omni.Moon.MoonDefinition",true);
            foreach (string method in new[]{"HeightPackName","AlbedoPackName"})
            {
                var name=definition.GetMethod(method);
                for (int face=0;face<6;face++)
                {
                    string file=Path.Combine(folder,(string)name.Invoke(null,new object[]{face}));
                    if (!File.Exists(file) || new FileInfo(file).Length==0)
                        throw new FileNotFoundException("Generate Moon data with MoonAlbedoPackBuilder.BuildAllCommandLine",file);
                }
            }
            Debug.Log("Moon capture verified 12 nonempty local packs in "+folder);
        }

        static bool MoonReady()
        {
            var host=Property(Property(globe,"Streaming"),"Host");
            var stats=host.GetType().GetMethod("GetStats").Invoke(host,null);
            string levels=(string)terrain.GetType().GetMethod("DescribeSelectedLevels").Invoke(terrain,null);
            bool unchanged=lastLevels==levels;
            lastLevels=levels;
            return unchanged && (int)stats.GetType().GetField("Pending").GetValue(stats)==0 &&
                (int)stats.GetType().GetField("InFlightRequests").GetValue(stats)==0 &&
                (int)Property(terrain,"PendingGeneration")==0 && !(bool)Property(tour,"WaitingForTerrain");
        }

        static void StartSaturn()
        {
            var type=Type.GetType("Omni.SolarSystem.SolarSystemDirector, Omni.SolarSystem.Runtime",true);
            globe=(Behaviour)UnityEngine.Object.FindAnyObjectByType(type);
            if (!globe || !(bool)Property(globe,"Started") || (Camera)Property(globe,"RenderCamera")!=view)
                throw new InvalidOperationException("SolarSystem camera is not ready");
            type.GetProperty("InputSuppressed").SetValue(globe,true);
            var clock=Property(globe,"Clock");
            clock.GetType().GetMethod("SetScale").Invoke(clock,new object[]{0d});
            type.GetMethod("SetEpoch").Invoke(globe,new object[]{new DateTime(2026,10,30,23,43,35,DateTimeKind.Utc)});
            var go=type.GetMethod("GoTo");
            go.Invoke(globe,new[]{Enum.Parse(go.GetParameters()[0].ParameterType,"Saturn")});
            ring=GameObject.Find("SaturnRing").GetComponent<MeshRenderer>();
            if (!ring) throw new InvalidOperationException("Missing SaturnRing mesh");
            Debug.Log($"Saturn ring before control backend={RadialBatchRendererRegistry.Mode} suppressed={ring.forceRenderingOff} enabled={ring.enabled}");
            originalMode=RadialBatchRendererRegistry.Mode;
            OmniRenderingModeSettings.Suspend();
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            if (!ring || ring.forceRenderingOff) throw new InvalidOperationException("Saturn ring renderer unavailable");
        }

        static bool SaturnReady()
        {
            string pose=LogicalPose(view);
            stable=lastPose==pose && Property(globe,"SelectedBody")?.ToString()=="Saturn" ? stable+1 : 0;
            lastPose=pose;
            if (EditorApplication.timeSinceStartup>=nextStatus)
            {
                nextStatus=EditorApplication.timeSinceStartup+5;
                Debug.Log($"Saturn frame={lastFrame} stable={stable} active={ring.enabled} visible={ring.isVisible} status={Property(globe,"SaturnRingRenderStatus")} failure={Property(globe,"SaturnRingRenderFailure")}");
            }
            return stable>=20;
        }

        static void JourneyTick()
        {
            string root=SessionState.GetString(JourneyKey,"");
            if (root=="") return;
            try
            {
                if (EditorApplication.timeSinceStartup>deadline) throw new TimeoutException($"Unsettled {PlanetName} cells={lastCells}");
                if (!Application.isPlaying || Time.frameCount<3 || lastFrame==Time.frameCount) return;
                lastFrame=Time.frameCount;
                if (SaturnRun && UnityEngine.SceneManagement.SceneManager.GetActiveScene().path!=SolarPath)
                {
                    // Construct the non-serialized simulation only after the Play-mode assembly reload.
                    if (SessionState.GetBool(JourneyKey+".solarLoaded",false))
                        throw new InvalidOperationException("SolarSystem scene failed to activate");
                    SessionState.SetBool(JourneyKey+".solarLoaded",true);
                    EditorSceneManager.LoadSceneInPlayMode(SolarPath,new UnityEngine.SceneManagement.LoadSceneParameters(
                        UnityEngine.SceneManagement.LoadSceneMode.Single));
                    return;
                }
                if (!view)
                {
                    view=GameObject.Find("Main Camera").GetComponent<Camera>();
                    if (view.targetTexture) throw new InvalidOperationException("Unexpected camera target");
                    warmTarget=new RenderTexture(new RenderTextureDescriptor(1280,720)
                    {
                        graphicsFormat=UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB,
                        depthStencilFormat=UnityEngine.Experimental.Rendering.GraphicsFormat.D32_SFloat_S8_UInt,
                        msaaSamples=1
                    });
                    if (!warmTarget.Create()) throw new InvalidOperationException(PlanetName+" camera target");
                    view.targetTexture=warmTarget;
                    if (SaturnRun) StartSaturn();
                    else if (MoonRun)
                    {
                        globe=UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()
                            .SelectMany(r=>r.GetComponentsInChildren<Behaviour>()).Single(b=>b && b.GetType().Name=="MoonStreamingSetup");
                        tour=(Behaviour)view.GetComponent("MoonOrbitTour");
                        tour.GetType().GetProperty("Paused").SetValue(tour,true);
                        double seconds=Environment.GetCommandLineArgs().Contains("-moonTycho") ? 80d : 0d;
                        tour.GetType().GetMethod("Seek").Invoke(tour,new object[]{seconds});
                        readTerrain=Type.GetType("Omni.Moon.PlanetTerrainDiagnostics, Omni.Demos.Moon",true).GetMethod("Read");
                    }
                    else
                    {
                        globe=(Behaviour)GameObject.Find("EarthRoot").GetComponent("EarthToMoonEarthSurface");
                        terrain=(Behaviour)globe.GetComponent("PlanetHeightTerrainSource");
                        atmosphere=(Behaviour)view.GetComponent("EarthToMoonAtmosphere");
                        var director=GameObject.Find("Demo Director").GetComponent("EarthToMoonDirector");
                        director.GetType().GetMethod("Seek").Invoke(director,new object[]{0d});
                        globe.GetType().GetMethod("OverrideUpdateBudget").Invoke(globe,new object[]{40d});
                    }
                    pipelinePath=AssetDatabase.GetAssetPath(GraphicsSettings.currentRenderPipeline);
                    registration=RadialGlobalRenderSystem.RegisterAdditionalSharedCameraPacketTargetProvider(
                        ()=>RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.GlobalShaderPacket);
                    ShaderUtil.allowAsyncCompilation=false;
                    Debug.Log(PlanetName+" Play terrain warm-up "+pipelinePath);
                    return;
                }
                if (SaturnRun)
                {
                    if (!SaturnReady()) return;
                }
                else if (!TerrainReady()) return;
                bool reverse=Environment.GetCommandLineArgs().Contains("-reverseCapture");
                captures ??= CapturePlanetGroup(root,reverse);
                if (captures.MoveNext()) return;
                File.WriteAllText(root+"/completed.txt",DateTime.UtcNow.ToString("O"));
                Debug.Log("H2 samples: "+root);
                FinishJourney(0);
            }
            catch (Exception e) { Debug.LogException(e); FinishJourney(1); }
        }

        static bool TerrainReady()
        {
                if (MoonRun && !terrain)
                {
                    terrain=(Behaviour)Property(globe,"Terrain");
                    if (!terrain) return false;
                    CheckMoonPacks();
                    terrain.GetType().GetProperty("CollectCameraDiagnostics").SetValue(terrain,true);
                }
                var diag=MoonRun ? readTerrain.Invoke(null,new object[]{terrain}) : Property(globe,"Diagnostics");
                int cells=(int)diag.GetType().GetField("DrawnCells").GetValue(diag);
                bool settled=(bool)diag.GetType().GetProperty("IsSettled").GetValue(diag);
                stable=settled && cells==lastCells && (!MoonRun || MoonReady()) ? stable+1 : 0;
                lastCells=cells;
                if (EditorApplication.timeSinceStartup>=nextStatus)
                {
                    nextStatus=EditorApplication.timeSinceStartup+5;
                    var state=string.Join(" ",new[]{"LastCollectedStage","LastNotReadyCells","CellsInFlight","FailedCells","LastError"}
                        .Select(key=>key+"="+terrain.GetType().GetProperty(key)?.GetValue(terrain)));
                    if (MoonRun)
                    {
                        var cameras=(System.Collections.Generic.IReadOnlyDictionary<string,string>)Property(terrain,"CameraDiagnostics");
                        cameras.TryGetValue(view.name,out var selection);
                        state+=" "+string.Join(" ",new[]{"PhaseName","AltitudeMeters","ViewPitchDegrees","WaitingForTerrain"}
                            .Select(key=>key+"="+Property(tour,key)))+" "+selection;
                    }
                    Debug.Log($"{PlanetName} settling frame={lastFrame} cells={cells} settled={settled} stable={stable} {state}");
                }
                deepest=(int)diag.GetType().GetField("DeepestLevel").GetValue(diag);
                return stable>=20;
        }

        static void CapturePlanet(string root,string mode,UniversalRenderPipelineAsset pipeline,UniversalRendererData renderer)
        {
            var driver=view.GetComponent<RadialCamera>();
            var report=new Capture { scene=PlanetPath,requested=mode,device=SystemInfo.graphicsDeviceVersion,
                logicalPose=LogicalPose(view),
                effect=SaturnRun ? "SaturnRing" : MoonRun ? "" : "Atmosphere",gpu=SystemInfo.graphicsDeviceName,position=view.transform.position,rotation=view.transform.rotation,
                stackCount=view.GetUniversalAdditionalCameraData().cameraStack.Count,
                deepestLevel=deepest };
            if (!((Omni.Logical.Scalar)driver.nearClip).TryToDouble(out report.logicalNear) ||
                !((Omni.Logical.Scalar)driver.farClip).TryToDouble(out report.logicalFar))
                throw new InvalidOperationException("Invalid "+PlanetName+" range");
            string path=root+"/"+PlanetName+"/matched/"+mode;
            float near=view.nearClipPlane,far=view.farClipPlane;
            var oldNear=driver.nearClip;
            var oldFar=driver.farClip;
            Vector3 savedPosition=view.transform.position;
            try
            {
                view.targetTexture=null;
                driver.enabled=report.radialEnabled=!mode.StartsWith("standard",StringComparison.Ordinal);
                if (SaturnRun && !report.radialEnabled)
                {
                    // A RadialCamera component retains a finite origin proxy even while disabled.
                    if (!view.GetComponent<Omni.Logical.Transform>().TryGetWorld(out var eye,out _,out _) ||
                        !eye.TryToFloat3(out var p)) throw new InvalidOperationException("Missing finite SolarSystem camera pose");
                    view.transform.position=new Vector3(p.x,p.y,p.z);
                }
                if (SaturnRun)
                    Debug.Log($"Saturn {mode} camera={view.transform.position} ring={ring.transform.position} bounds={ring.bounds} shader={ring.sharedMaterial.shader.name}");
                report.physicalClip=Environment.GetCommandLineArgs().Contains("-journeyClip");
                if (report.physicalClip)
                {
                    view.farClipPlane=SaturnRun ? 1e10f : MoonRun ? 10000000f : (float)report.logicalFar;
                    // The native camera sees Saturn hundreds of millions of metres away.
                    // Radial rasterization draws its mapped position close to the camera.
                    view.nearClipPlane=SaturnRun && !report.radialEnabled && Environment.GetCommandLineArgs().Contains("-saturnNear")
                        ? 1e6f : (float)report.logicalNear;
                }
                if (SaturnRun && Environment.GetCommandLineArgs().Contains("-saturnMatchRange"))
                {
                    if (!Omni.Logical.Scalar.TryFromDouble(1e6,out var n) || !Omni.Logical.Scalar.TryFromDouble(1e10,out var f))
                        throw new InvalidOperationException("Saturn comparison range");
                    driver.nearClip=n;
                    driver.farClip=f;
                    report.logicalNear=1e6;
                    report.logicalFar=1e10;
                    if (!report.radialEnabled) view.nearClipPlane=1e6f;
                }
                report.physicalCamera=view.transform.position;
                report.unityNear=view.nearClipPlane;
                report.unityFar=view.farClipPlane;
                Action<bool> control=SaturnRun ? on=>ring.forceRenderingOff=!on : MoonRun ? null : on=>atmosphere.enabled=on;
                Draw(pipeline,view,report,path+".png",true,terrain,control,renderer);
                if (LogicalPose(view)!=report.logicalPose) throw new InvalidOperationException(PlanetName+" camera moved during capture");
                Debug.Log($"Journey capture {mode} {report.result} cells={report.drawnCells} level={report.deepestLevel} frame={Time.frameCount}");
            }
            finally
            {
                driver.nearClip=oldNear;
                driver.farClip=oldFar;
                if (SaturnRun && !report.radialEnabled) view.transform.position=savedPosition;
                view.nearClipPlane=near;view.farClipPlane=far;driver.enabled=true;
                view.targetTexture=warmTarget;
                File.WriteAllText(path+".json",JsonUtility.ToJson(report,true));
            }
        }

        static void FinishJourney(int result)
        {
            EditorApplication.update-=JourneyTick;
            SessionState.EraseString(JourneyKey);
            SessionState.EraseBool(JourneyKey+".solarLoaded");
            captures?.Dispose();
            if (originalMode.HasValue)
            {
                try { RadialSceneBatchRendererService.SetMode(originalMode.Value); }
                finally { OmniRenderingModeSettings.Resume(); originalMode=null; }
            }
            if (warmTarget)
            {
                if (view && view.targetTexture==warmTarget) view.targetTexture=null;
                warmTarget.Release();
                UnityEngine.Object.Destroy(warmTarget);
            }
            registration?.Dispose();
            SessionState.SetInt(ExitKey,result);
            EditorApplication.update+=ExitAfterPlay;
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
        }

        static void ExitAfterPlay()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isPlaying) return;
            EditorApplication.update-=ExitAfterPlay;
            int result=SessionState.GetInt(ExitKey,1);
            SessionState.EraseInt(ExitKey);
            EditorApplication.Exit(result);
        }
    }
}
