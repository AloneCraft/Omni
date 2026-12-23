using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.BatchRendering;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    // サンプルに保存された Base/Overlay を同一シーンのまま比較する。ソースの設定や材質は保存しない。
    public static partial class H2SampleCapture
    {
        const string Samples = "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/";
        const int Width = 1280, Height = 720;

        [Serializable]
        sealed class Observation
        {
            public string cameraName, role, attachment, status;
            public ulong cameraId;
            public float fov;
            public bool packet;
            public Vector4 range;
            public Matrix4x4 projection;
            public int records;

            public void Record(RenderGraph graph, ContextContainer frame)
            {
                var camera = frame.Get<UniversalCameraData>().camera;
                cameraId = EntityId.ToULong(camera.GetEntityId());
                cameraName = camera.name;
                role = camera.GetUniversalAdditionalCameraData().renderType.ToString();
                fov = camera.fieldOfView;
                projection = frame.Get<UniversalCameraData>().GetProjectionMatrix();
                attachment = graph.GetRenderTargetInfo(frame.Get<UniversalResourceData>().activeDepthTexture).format.ToString();
                packet = RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(), out var p);
                range = p.LinearDepthRange;
                records++;
            }
        }

        sealed class ObservationPass : ScriptableRenderPass
        {
            public Observation data;
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame) => data.Record(graph, frame);
        }

        [Serializable]
        sealed class Capture
        {
            public string scene, requested, device, result, reason;
            public string requestedFormat, selectedFormat, selectedTexture, targetFormat, gpu;
            public int stackCount, converted, projectors;
            public float unityNear, unityFar;
            public double logicalNear, logicalFar;
            public bool radialEnabled, physicalClip;
            public string effect;
            public int effectChanged;
            public int bodyChanged;
            public Vector3 physicalCamera;
            public int atmospherePasses, terrainChanged, usedSlots;
            public int drawnCells, deepestLevel;
            public bool cloudVolume;
            public string terrainFailure, terrainCamera;
            public int selectedTiles, centerChanged, centerPixels, distanceInRange, distanceTooShort, distanceTooLong;
            public Vector3 position;
            public string logicalPose;
            public Quaternion rotation;
            public List<string> unchanged = new();
            public List<Observation> views = new();
        }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only.");
            var root = "TestResults/H2Samples/" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            bool earth = Environment.GetCommandLineArgs().Contains("-earth2Six");
            bool journey = Environment.GetCommandLineArgs().Contains("-earthToMoonSix") || MoonRun || SaturnRun;
            if (journey) { BeginJourney(root); return; }
            var source = earth ? (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline :
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                Samples + "SharedAssets/Settings/PackageSamplesURPAsset.asset");
            if (!source) throw new FileNotFoundException("PackageSamplesURPAsset");
            var quality = QualitySettings.renderPipeline;
            var qualityPath = AssetDatabase.GetAssetPath(quality);
            var mode = RadialBatchRendererRegistry.Mode;
            bool asyncShaders = ShaderUtil.allowAsyncCompilation;
            int failures = 0;
            OmniRenderingModeSettings.Suspend();
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                using var registration = RadialGlobalRenderSystem.RegisterAdditionalSharedCameraPacketTargetProvider(
                    () => RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.GlobalShaderPacket);
                if (earth) CompareEarth(root + "/Earth2/matched",source);
                else foreach (string path in Environment.GetCommandLineArgs().Contains("-litBaseOnly") ? new[] { "Shaders/Lit@Base" } : new[] { "Shaders/Lit", "Decals/PaintSplat", "CameraStacking/MixedFOV", "Shaders/Lit@Base", "CameraStacking/MixedFOV@Base" })
                {
                    string name = Path.GetFileName(path);
                    string output = $"{root}/{name}/matched";
                    Directory.CreateDirectory(output);
                    try { Compare(source, $"{Samples}{path.Replace("@Base", "")}/{name.Replace("@Base", "")}.unity", output, name.EndsWith("@Base", StringComparison.Ordinal)); }
                    catch (Exception ex)
                    {
                        failures++;
                        File.WriteAllText(output + "/failure.txt", ex.ToString());
                        Debug.LogException(ex);
                    }
                }
            }
            finally
            {
                if (!quality && !string.IsNullOrEmpty(qualityPath))
                    quality = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(qualityPath);
                QualitySettings.renderPipeline = quality;
                RadialSceneBatchRendererService.SetMode(mode);
                ShaderUtil.allowAsyncCompilation = asyncShaders;
                OmniRenderingModeSettings.Resume();
            }
            Debug.Log($"H2 samples: {root}, failures={failures}");
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        static void CompareEarth(string output, UniversalRenderPipelineAsset source)
        {
            const string scenePath = "Assets/Omni/Demos/Earth2/Earth2.unity";
            string pipelinePath=AssetDatabase.GetAssetPath(source);
            if (string.IsNullOrEmpty(pipelinePath)) throw new InvalidOperationException("Earth2 pipeline asset required");
            Directory.CreateDirectory(output);
            var scene = EditorSceneManager.OpenScene(scenePath,OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<Transform>(true))
                .Select(t=>t.gameObject).ToArray();
            var camera = roots.Single(r=>r.name=="Main Camera").GetComponent<Camera>();
            var driver = camera.GetComponent<RadialCamera>();
            // The manager test assembly is also built without optional demos.
            var surface = (Behaviour)roots.Single(r=>r.name=="Earth").GetComponent("Earth2Surface");
            var data = camera.GetUniversalAdditionalCameraData();
            if (!surface || !surface.enabled || !driver || !driver.enabled || data.cameraStack.Count!=0)
                throw new InvalidOperationException("Unexpected Earth2 scene setup");
            foreach (string asset in new[] { "Shared/Earth/Shaders/EarthSky.shader", "Earth2/Shaders/Earth2Storm.shader",
                "EarthToMoon/Shaders/AtmosphereComposite.shader" })
            {
                var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Omni/Demos/"+asset);
                if (!shader || !shader.isSupported) throw new InvalidOperationException(asset);
                var material=new Material(shader) { hideFlags=HideFlags.HideAndDontSave };
                try
                {
                    for (int pass=0;pass<material.passCount;pass++) ShaderUtil.CompilePass(material,pass,true);
                    if (ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Shader failed: "+asset);
                    Debug.Log($"Earth2 compiled {asset} passes={material.passCount}");
                }
                finally { Object.DestroyImmediate(material); }
            }
            bool storm=Environment.GetCommandLineArgs().Contains("-earth2Storm");
            bool physicalClip=storm || Environment.GetCommandLineArgs().Contains("-earth2PhysicalClip");
            Action<bool> effect=null;
            if (storm)
            {
                // Over open ocean the sphere used by diagnostic 6 is also the terrain surface.
                var orbit=camera.GetComponent("EarthOrbitCamera");
                orbit.GetType().GetMethod("SetPose",Enumerable.Repeat(typeof(double),5).ToArray())
                    .Invoke(orbit,new object[]{0d,80d,1500d,0d,-90d});
                var rain=roots.Single(r=>r.name=="Rain").GetComponent("Earth2Precipitation");
                var veil=roots.Single(r=>r.name=="Storm").GetComponent("Earth2Storm");
                var intensity=rain.GetType().GetProperty("Intensity");
                var update=veil.GetType().GetMethod("UpdateVeil");
                effect=enabled=>
                {
                    intensity.SetValue(rain,enabled ? 1f : 0f);
                    update.Invoke(veil,new object[]{0f});
                };
                effect(true);
            }
            if (physicalClip)
            {
                // One Unity unit per metre. Include the whole planet for the native perspective control.
                var orbit=camera.GetComponent("EarthOrbitCamera");
                double altitude=(double)orbit.GetType().GetProperty("AltitudeMeters").GetValue(orbit);
                double radius=(double)surface.GetType().GetProperty("Radius").GetValue(surface);
                if (!((Omni.Logical.Scalar)driver.nearClip).TryToFloat(out float near)) throw new InvalidOperationException("Earth near");
                camera.farClipPlane=(float)(altitude+2*radius);
                camera.nearClipPlane=near;
            }
            try
            {
                foreach (string mode in new[] { "standard16","standard24","standard","d16","d24","d32" })
                {
                    if (Environment.GetCommandLineArgs().Contains("-earth2H2Only") && mode.StartsWith("standard",StringComparison.Ordinal)) continue;
                    driver.enabled = !mode.StartsWith("standard",StringComparison.Ordinal);
                    var report = new Capture { scene=scenePath,requested=mode,device=SystemInfo.graphicsDeviceVersion,
                        effect=storm ? "RainVeil" : "",
                        gpu=SystemInfo.graphicsDeviceName, position=camera.transform.position,rotation=camera.transform.rotation,
                        unityNear=camera.nearClipPlane,unityFar=camera.farClipPlane,radialEnabled=driver.enabled,physicalClip=physicalClip };
                    if (!((Omni.Logical.Scalar)driver.nearClip).TryToDouble(out report.logicalNear) ||
                        !((Omni.Logical.Scalar)driver.farClip).TryToDouble(out report.logicalFar))
                        throw new InvalidOperationException("Invalid Earth2 clipping range");
                    string path=output+"/"+mode;
                    try
                    {
                        // Switching pipelines can unload the unreferenced original during VFX reimport.
                        source=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelinePath);
                        if (!source) throw new FileNotFoundException(pipelinePath);
                        Draw(source,camera,report,path+".png",true,surface,effect);
                    }
                    catch (Exception ex) { report.result="Unavailable"; report.reason=ex.Message; throw; }
                    finally
                    {
                        File.WriteAllText(path+".json",JsonUtility.ToJson(report,true));
                        Debug.Log($"Earth2 {mode} {report.result} {report.reason} tiles={report.selectedTiles} center={report.centerChanged}/{report.centerPixels}");
                    }
                }
            }
            finally { EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single); }
        }

        static void Compare(UniversalRenderPipelineAsset source, string path, string output, bool baseOnly)
        {
            // CheckAssignedRenderPipelineAsset は Awake で参照の一致を検査してカメラを有効化する。
            QualitySettings.renderPipeline = source;
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            var copies = new Dictionary<Material, Material>();
            var unchanged = new List<string>();
            try
            {
                var roots = scene.GetRootGameObjects();
                var camera = roots.SelectMany(r => r.GetComponentsInChildren<Camera>())
                    .Single(c => c.CompareTag("MainCamera") && c.isActiveAndEnabled);
                // Additional isolated comparison. Keep the complete original stack as its own capture.
                if (baseOnly) camera.GetUniversalAdditionalCameraData().cameraStack.Clear();
                if (Environment.GetCommandLineArgs().Contains("-probeSolidBackground"))
                    camera.clearFlags = CameraClearFlags.SolidColor;
                var view = camera.worldToCameraMatrix;
                var projection = camera.projectionMatrix;
                bool six = Environment.GetCommandLineArgs().Contains("-productSix");
                foreach (string mode in six ? new[] { "standard16", "standard24", "standard", "d16", "d24", "d32" } :
                    Environment.GetCommandLineArgs().Contains("-d32First") ? new[] { "standard", "d32", "d24" } : new[] { "standard", "d24", "d32" })
                {
                    if (!mode.StartsWith("standard", StringComparison.Ordinal) && copies.Count == 0) ConvertScene(scene, copies, unchanged);
                    if (camera.worldToCameraMatrix != view || camera.projectionMatrix != projection)
                        throw new InvalidOperationException("Camera changed between captures.");
                    var report = new Capture { scene = path, requested = mode, position = camera.transform.position,
                        rotation = camera.transform.rotation, converted = copies.Count, unchanged = unchanged,
                        gpu = SystemInfo.graphicsDeviceName, device = SystemInfo.graphicsDeviceVersion, stackCount = camera.GetUniversalAdditionalCameraData().cameraStack.Count,
                        projectors = roots.Sum(r => r.GetComponentsInChildren<DecalProjector>().Length) };
                    try { Draw(source, camera, report, output + "/" + mode + ".png", six); }
                    catch (Exception ex) { report.result = "Unavailable"; report.reason = ex.Message; throw; }
                    finally { File.WriteAllText(output + "/" + mode + ".json", JsonUtility.ToJson(report, true)); }
                }
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                foreach (var copy in copies.Values) Object.DestroyImmediate(copy);
            }
        }

        static void ConvertScene(Scene scene, Dictionary<Material, Material> copies, List<string> unchanged)
        {
            Material Convert(Material original)
            {
                if (!original) return original;
                if (copies.TryGetValue(original, out var copy)) return copy;
                string path = AssetDatabase.GetAssetPath(original.shader);
                Shader shader = path.StartsWith(OmniStandardUrpSources.UrpPrefix, StringComparison.Ordinal)
                    ? AssetDatabase.LoadAssetAtPath<Shader>(OmniStandardUrpSources.GetGeneratedShaderPath(
                        path.Substring(OmniStandardUrpSources.UrpPrefix.Length))) : null;
                if (path.StartsWith("Assets/", StringComparison.Ordinal) && path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                {
                    if (!RadialMaterialPreparationService.TryResolveRadialShader(original.shader, true,
                        out shader, out _, out var reason) || !shader || shader == original.shader ||
                        !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                        throw new InvalidOperationException($"Graph conversion failed for {path}: {reason}");
                }
                if (!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                {
                    string id = original.name + " / " + original.shader.name;
                    if (!unchanged.Contains(id)) unchanged.Add(id);
                    return original;
                }
                copy = new Material(original) { shader = shader, renderQueue = original.renderQueue,
                    hideFlags = HideFlags.HideAndDontSave };
                copies.Add(original, copy);
                return copy;
            }
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                    renderer.sharedMaterials = renderer.sharedMaterials.Select(Convert).ToArray();
                foreach (var decal in root.GetComponentsInChildren<DecalProjector>(true))
                    decal.material = Convert(decal.material);
            }
            // AutoApply のカメラ付与処理をこのシーンだけに限定。プロジェクトの切替設定は変更しない。
            if (copies.Count == 0) throw new InvalidOperationException("No generated URP materials available.");
            OmniCameraScanner.EnsureRadialCameras(scene);
        }

        internal static UniversalRendererData CloneRenderer(UniversalRendererData original, bool cloneFeatures,
            List<UniversalRendererData> renderers, List<ScriptableRendererFeature> features)
        {
            var renderer=Object.Instantiate(original);
            renderer.hideFlags=HideFlags.HideAndDontSave;
            renderers.Add(renderer);
            // Leaving feature references shared can release the next renderer's decal manager.
            if (cloneFeatures)
                for (int j=0;j<renderer.rendererFeatures.Count;j++)
                {
                    var feature=renderer.rendererFeatures[j];
                    if (!feature) continue;
                    var copy=Object.Instantiate(feature);
                    copy.hideFlags=HideFlags.HideAndDontSave;
                    features.Add(copy);
                    renderer.rendererFeatures[j]=copy;
                }
            renderer.depthPrimingMode=DepthPrimingMode.Disabled;
            renderer.tileOnlyMode=false;
            return renderer;
        }

        static IEnumerator<bool> CapturePlanetGroup(string root, bool reverse)
        {
            var source=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelinePath);
            var pipeline=Object.Instantiate(source);
            var renderers=new List<UniversalRendererData>();
            var features=new List<ScriptableRendererFeature>();
            var data=view.GetUniversalAdditionalCameraData();
            int originalIndex;
            using (var settings=new SerializedObject(data))
                originalIndex=settings.FindProperty("m_RendererIndex").intValue;
            try
            {
                pipeline.hideFlags=HideFlags.HideAndDontSave;
                pipeline.msaaSampleCount=1;
                pipeline.renderScale=1;
                pipeline.gpuResidentDrawerEnableOcclusionCullingInCameras=false;
                using (var settings=new SerializedObject(pipeline))
                {
                    var list=settings.FindProperty("m_RendererDataList");
                    var original=(UniversalRendererData)list.GetArrayElementAtIndex(0).objectReferenceValue;
                    list.arraySize=Math.Max(list.arraySize,3);
                    foreach (var format in new[]{GraphicsFormat.D16_UNorm,GraphicsFormat.D24_UNorm_S8_UInt,GraphicsFormat.D32_SFloat_S8_UInt})
                    {
                        var renderer=CloneRenderer(original,true,renderers,features);
                        renderer.depthAttachmentFormat=(DepthFormat)format;
                        renderer.depthTextureFormat=(DepthFormat)format;
                        list.GetArrayElementAtIndex(renderers.Count-1).objectReferenceValue=renderer;
                    }
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                QualitySettings.renderPipeline=pipeline;
                bool? previousStandard=null;
                foreach (string mode in reverse ? PlanetModes.Reverse() : PlanetModes)
                {
                    bool standard=mode.StartsWith("standard",StringComparison.Ordinal);
                    // Virtual geometry reuses camera draws inside a frame. Change coordinate
                    // systems only across frames and keep the same pipeline throughout.
                    if (previousStandard.HasValue && standard!=previousStandard.Value) yield return true;
                    previousStandard=standard;
                    int slot=Array.IndexOf(PlanetModes,mode)%3;
                    data.SetRenderer(slot);
                    CapturePlanet(root,mode,pipeline,renderers[slot]);
                }
            }
            finally
            {
                data.SetRenderer(originalIndex);
                QualitySettings.renderPipeline=source ? source : AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelinePath);
                Object.DestroyImmediate(pipeline);
                foreach (var renderer in renderers) Object.DestroyImmediate(renderer);
                foreach (var feature in features) Object.DestroyImmediate(feature);
            }
        }

        static void Draw(UniversalRenderPipelineAsset source, Camera camera, Capture report, string file, bool six,
            Behaviour terrain=null, Action<bool> effect=null, UniversalRendererData prepared=null)
        {
            bool standard = report.requested.StartsWith("standard", StringComparison.Ordinal);
            var format = report.requested switch
            {
                "standard16" or "d16" => GraphicsFormat.D16_UNorm,
                "standard24" or "d24" => GraphicsFormat.D24_UNorm_S8_UInt,
                _ => GraphicsFormat.D32_SFloat_S8_UInt
            };
            report.requestedFormat = format.ToString();
            if (six && !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render))
            {
                report.result = "Unavailable";
                report.reason = "UnsupportedRenderFormat";
                return;
            }
            var pipeline = prepared ? source : Object.Instantiate(source);
            string restorePath=terrain ? AssetDatabase.GetAssetPath(source) : null;
            var renderers = new List<UniversalRendererData>();
            var features = new List<ScriptableRendererFeature>();
            var previous = RenderTexture.active;
            var target = new RenderTexture(new RenderTextureDescriptor(Width, Height)
                { graphicsFormat = GraphicsFormat.R8G8B8A8_SRGB, depthStencilFormat = format, msaaSamples = 1 });
            Texture2D image = null;
            target.hideFlags = pipeline.hideFlags = HideFlags.HideAndDontSave;
            void Observe(ScriptableRenderContext _, Camera current)
            {
                if (current != camera && !camera.GetUniversalAdditionalCameraData().cameraStack.Contains(current)) return;
                var observation = new ObservationPass { data = new Observation(), renderPassEvent = RenderPassEvent.AfterRenderingOpaques };
                report.views.Add(observation.data);
                current.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(observation);
            }
            try
            {
                if (prepared)
                {
                    report.selectedFormat=((GraphicsFormat)prepared.depthAttachmentFormat).ToString();
                    report.selectedTexture=((GraphicsFormat)prepared.depthTextureFormat).ToString();
                    if (report.selectedFormat!=report.requestedFormat || report.selectedTexture!=report.requestedFormat)
                    {
                        report.result="Unavailable";
                        report.reason="RendererSubstitution";
                        return;
                    }
                }
                else
                {
                    pipeline.msaaSampleCount = 1;
                    pipeline.renderScale = 1;
                    pipeline.gpuResidentDrawerEnableOcclusionCullingInCameras = false;
                    using (var settings = new SerializedObject(pipeline))
                    {
                        var list = settings.FindProperty("m_RendererDataList");
                        foreach (int i in terrain ? new[] { 0 } : new[] { 0, 6 })
                        {
                            var slot = list.GetArrayElementAtIndex(i);
                            var renderer=CloneRenderer((UniversalRendererData)slot.objectReferenceValue,terrain,renderers,features);
                            renderer.depthAttachmentFormat = (DepthFormat)format;
                            renderer.depthTextureFormat = six ? (DepthFormat)format : DepthFormat.Depth_32;
                            report.selectedFormat = ((GraphicsFormat)renderer.depthAttachmentFormat).ToString();
                            report.selectedTexture = ((GraphicsFormat)renderer.depthTextureFormat).ToString();
                            if (six && (report.selectedFormat != report.requestedFormat || report.selectedTexture != report.requestedFormat))
                            {
                                report.result = "Unavailable";
                                report.reason = "RendererSubstitution";
                                return;
                            }
                            slot.objectReferenceValue = renderer;
                        }
                        settings.ApplyModifiedPropertiesWithoutUndo();
                    }
                    QualitySettings.renderPipeline = pipeline;
                }
                bool created = target.Create();
                report.targetFormat = created ? target.depthStencilFormat.ToString() : "None";
                if (!created || target.depthStencilFormat != format)
                {
                    if (!six) throw new InvalidOperationException("Depth target unavailable: " + format);
                    report.result = "Unavailable";
                    report.reason = created ? "TargetSubstitution" : "TargetCreationFailed";
                    return;
                }
                var originalClear = camera.clearFlags;
                var request = new RenderPipeline.StandardRequest { destination = target };
                if (!RenderPipeline.SupportsRenderRequest(camera, request))
                    throw new InvalidOperationException("URP StandardRequest unsupported");
                var atmosphere=report.effect=="Atmosphere" ? camera.GetComponent("EarthToMoonAtmosphere") : null;
                int PassCount() => (int)atmosphere.GetType().GetProperty("RecordedCount").GetValue(null);
                RenderPipeline.SubmitRenderRequest(camera, request);
                int before=atmosphere ? PassCount() : 0;
                if (camera.clearFlags != originalClear) throw new InvalidOperationException("Warm-up changed camera clear flags");
                RenderPipelineManager.beginCameraRendering += Observe;
                RenderPipeline.SubmitRenderRequest(camera, request);
                bool planet=atmosphere || report.scene==MoonPath;
                if (planet)
                {
                    if (atmosphere)
                    {
                        report.atmospherePasses=PassCount()-before;
                        report.cloudVolume=(bool)atmosphere.GetType().GetProperty("VolumePassEnabled").GetValue(null);
                    }
                    report.usedSlots=(int)terrain.GetType().GetProperty("UsedSlots").GetValue(terrain);
                    report.drawnCells=(int)terrain.GetType().GetProperty("LastDrawnCells").GetValue(terrain);
                    report.terrainFailure=(string)terrain.GetType().GetProperty("LastError")?.GetValue(terrain);
                    Debug.Log($"{PlanetName} {report.requested} atmosphere={report.atmospherePasses} volume={report.cloudVolume} slots={report.usedSlots} failure={report.terrainFailure}");
                }
                if (camera.clearFlags != originalClear) throw new InvalidOperationException("Capture changed camera clear flags");
                RenderTexture.active = target;
                image = new Texture2D(Width, Height, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                image.Apply(false, false);
                File.WriteAllBytes(file, image.EncodeToPNG());
                // The red sample sphere is opaque. A valid depth packet alone cannot prove it survived the sky pass.
                if (report.scene.EndsWith("/Shaders/Lit/Lit.unity", StringComparison.Ordinal) && report.stackCount == 0)
                {
                    var ball = image.GetPixel(590, Height - 420);
                    if (ball.r <= ball.g + 0.15f || ball.r <= ball.b + 0.15f)
                        throw new InvalidOperationException($"Lit red sphere not visible in {report.requested}: {ball}");
                }
                if (report.views.Count == 0 || report.views.Any(v => v.records == 0))
                    throw new InvalidOperationException("No depth observation for a rendered camera.");
                foreach (var v in report.views)
                    v.status = v.packet && v.range.w > 0 && v.range.z == -2 ? "H2-D32" :
                        v.packet && v.range.w > 0 && v.range.z == -1 ? "H2-D24" :
                        v.packet && v.range.w > 0 && v.range.z == -3 ? "H2-D16" : "NoH2";
                var main = report.views.Single(v => v.cameraId == EntityId.ToULong(camera.GetEntityId()));
                bool radial = camera.TryGetComponent<RadialCamera>(out var driver) && driver.enabled;
                bool matches = report.views.All(v => v.attachment == report.requestedFormat);
                bool applied = main.status == "H2-" + report.requested.ToUpperInvariant() && matches;
                if (six && !matches)
                {
                    report.result = "Fallback";
                    report.reason = "AttachmentSubstitution";
                    return;
                }
                report.result = standard ? "Standard" : applied && radial ? "Applied" : "Fallback";
                if (standard && (radial || main.status != "NoH2"))
                    throw new InvalidOperationException("Standard camera unexpectedly radial.");
                if (!standard && report.result == "Fallback")
                    report.reason = !radial ? "RadialCamera inactive" : report.stackCount > 0 ?
                        "Camera stack excludes H2" : "Requested H2 packet or attachment not observed";
                if (effect!=null)
                {
                    RenderPipelineManager.beginCameraRendering -= Observe;
                    var original=image.GetPixels32();
                    RenderTexture.active=previous;
                    try
                    {
                        effect(false);
                        RenderPipeline.SubmitRenderRequest(camera,request);
                        RenderTexture.active=target;
                        image.ReadPixels(new Rect(0,0,Width,Height),0,0,false);
                        image.Apply(false,false);
                        File.WriteAllBytes(Path.ChangeExtension(file,"without-effect.png"),image.EncodeToPNG());
                        var control=image.GetPixels32();
                        for(int i=0;i<original.Length;i++)
                        {
                            var a=original[i]; var b=control[i];
                            if (Math.Abs(a.r-b.r)+Math.Abs(a.g-b.g)+Math.Abs(a.b-b.b)>12) report.effectChanged++;
                        }
                        Debug.Log($"H2 effect {report.requested} {report.effect} changed={report.effectChanged}");
                        if (report.effectChanged==0)
                        {
                            if (report.scene!=SolarPath) throw new InvalidOperationException("Effect not visible: "+report.effect);
                            report.result="Unavailable";
                            report.reason="No visible Saturn ring in control comparison";
                        }
                    }
                    finally
                    {
                        image.SetPixels32(original);
                        image.Apply(false,false);
                        effect(true);
                    }
                }
                if (report.scene==SolarPath)
                {
                    var body=GameObject.Find("Saturn").GetComponent<MeshRenderer>();
                    if (!body || body.forceRenderingOff) throw new InvalidOperationException("Missing Saturn mesh");
                    var original=image.GetPixels32();
                    RenderTexture.active=previous;
                    try
                    {
                        body.forceRenderingOff=true;
                        RenderPipeline.SubmitRenderRequest(camera,request);
                        RenderTexture.active=target;
                        image.ReadPixels(new Rect(0,0,Width,Height),0,0,false);
                        image.Apply(false,false);
                        File.WriteAllBytes(Path.ChangeExtension(file,"without-body.png"),image.EncodeToPNG());
                        var control=image.GetPixels32();
                        for (int i=0;i<original.Length;i++)
                        {
                            var a=original[i];var b=control[i];
                            if (Math.Abs(a.r-b.r)+Math.Abs(a.g-b.g)+Math.Abs(a.b-b.b)>12) report.bodyChanged++;
                        }
                    }
                    finally { body.forceRenderingOff=false; }
                    Debug.Log($"Saturn {report.requested} body={report.bodyChanged}");
                    if (report.bodyChanged==0)
                    {
                        report.result="Unavailable";
                        report.reason="No visible Saturn body in control comparison";
                    }
                }
                else if (planet)
                {
                    var original=image.GetPixels32();
                    RenderPipelineManager.beginCameraRendering -= Observe;
                    RenderTexture.active=previous;
                    // Disabling PlanetLayerSource rebuilds the terrain cache and affects later captures.
                    int oldLayer=terrain.gameObject.layer, oldMask=camera.cullingMask;
                    int hiddenLayer=FindUnusedLayer(terrain.gameObject.scene);
                    try
                    {
                        terrain.gameObject.layer=hiddenLayer;
                        camera.cullingMask=oldMask & ~(1<<hiddenLayer);
                        RenderPipeline.SubmitRenderRequest(camera,request);
                        RenderTexture.active=target;
                        image.ReadPixels(new Rect(0,0,Width,Height),0,0,false);
                        image.Apply(false,false);
                        File.WriteAllBytes(Path.ChangeExtension(file,"without-terrain.png"),image.EncodeToPNG());
                        var control=image.GetPixels32();
                        for(int i=0;i<original.Length;i++)
                        {
                            var a=original[i];var b=control[i];
                            if (Math.Abs(a.r-b.r)+Math.Abs(a.g-b.g)+Math.Abs(a.b-b.b)>12) report.terrainChanged++;
                        }
                    }
                    finally
                    {
                        camera.cullingMask=oldMask;
                        terrain.gameObject.layer=oldLayer;
                    }
                    Debug.Log($"{PlanetName} {report.requested} terrain={report.terrainChanged}");
                    if ((atmosphere && report.atmospherePasses!=1) || report.drawnCells<=0 || report.usedSlots==0 || !string.IsNullOrEmpty(report.terrainFailure) || report.terrainChanged==0)
                    {
                        report.result="Unavailable";
                        report.reason=atmosphere ? "Atmosphere or Earth surface not verified" : "Moon surface not verified";
                    }
                }
                else if (terrain)
                {
                    RenderPipelineManager.beginCameraRendering -= Observe;
                    var type=terrain.GetType();
                    var stats=type.GetProperty("LastStats").GetValue(terrain);
                    report.selectedTiles=(int)stats.GetType().GetField("Selected").GetValue(stats);
                    report.terrainCamera=(string)type.GetProperty("LastCamera").GetValue(terrain);
                    report.terrainFailure=(string)type.GetProperty("LastFailure").GetValue(terrain);
                    // Authored pose looks straight down. The central square is inside the Earth disk.
                    var pixels=image.GetPixels32();
                    // EarthSky diagnostic 6 compares the recovered physical distance with an
                    // independent analytic ray/sphere intersection, before atmospheric correction.
                    float previousDebug=Shader.GetGlobalFloat("_EarthSkyDebug");
                    try
                    {
                        RenderTexture.active=previous;
                        effect?.Invoke(false);
                        Shader.SetGlobalFloat("_EarthSkyDebug",6);
                        RenderPipeline.SubmitRenderRequest(camera,request);
                        RenderTexture.active=target;
                        image.ReadPixels(new Rect(0,0,Width,Height),0,0,false);
                        image.Apply(false,false);
                        File.WriteAllBytes(Path.ChangeExtension(file,"distance.png"),image.EncodeToPNG());
                        var diagnostic=image.GetPixels32();
                        for(int y=Height/2-64;y<Height/2+64;y++)
                        for(int x=Width/2-64;x<Width/2+64;x++)
                        {
                            var c=diagnostic[y*Width+x];
                            if (c.g>c.r+32 && c.g>c.b+32) report.distanceInRange++;
                            else if (c.r>c.b+32) report.distanceTooShort++;
                            else if (c.b>c.g+32 && c.b>c.r+32) report.distanceTooLong++;
                        }
                    }
                    finally { Shader.SetGlobalFloat("_EarthSkyDebug",previousDebug); effect?.Invoke(true); }
                    Debug.Log($"Earth2 distance {report.requested} within10={report.distanceInRange} short={report.distanceTooShort} long={report.distanceTooLong}");
                    RenderTexture.active=previous;
                    terrain.enabled=false;
                    try
                    {
                        RenderPipeline.SubmitRenderRequest(camera,request);
                        RenderTexture.active=target;
                        image.ReadPixels(new Rect(0,0,Width,Height),0,0,false);
                        image.Apply(false,false);
                        File.WriteAllBytes(Path.ChangeExtension(file,"without-terrain.png"),image.EncodeToPNG());
                        var background=image.GetPixels32();
                        for(int y=Height/2-64;y<Height/2+64;y++)
                        for(int x=Width/2-64;x<Width/2+64;x++)
                        {
                            int p=y*Width+x;
                            var a=pixels[p];var b=background[p];
                            report.centerPixels++;
                            if (Math.Abs(a.r-b.r)+Math.Abs(a.g-b.g)+Math.Abs(a.b-b.b)>12) report.centerChanged++;
                        }
                    }
                    finally { terrain.enabled=true; }
                    if (report.selectedTiles<=0 || !string.IsNullOrEmpty(report.terrainFailure) ||
                        report.terrainCamera!=camera.name || report.centerChanged<report.centerPixels/2)
                    {
                        report.result="Unavailable";
                        report.reason=string.IsNullOrEmpty(report.terrainFailure) ?
                            $"Earth2 surface not verified ({report.selectedTiles} tiles, {report.centerChanged}/{report.centerPixels} center pixels)" :
                            report.terrainFailure;
                    }
                    if (!standard && (report.result!="Applied" || report.distanceInRange!=report.centerPixels))
                        throw new InvalidOperationException("Earth2 H2 distance or surface regression: "+report.requested);
                }
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= Observe;
                RenderTexture.active = previous;
                if (!source && !string.IsNullOrEmpty(restorePath))
                    source=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(restorePath);
                if (!prepared) QualitySettings.renderPipeline = source;
                if (image) Object.DestroyImmediate(image);
                Object.DestroyImmediate(target);
                if (!prepared) Object.DestroyImmediate(pipeline);
                foreach (var renderer in renderers) Object.DestroyImmediate(renderer);
                foreach (var feature in features) Object.DestroyImmediate(feature);
            }
        }
    }
}
