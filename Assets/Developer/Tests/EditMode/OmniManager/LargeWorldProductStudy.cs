using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using Omni.Verification;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;
using Scalar = Omni.Logical.Scalar;

namespace Omni.Editor.Manager.Tests
{
    // Dedicated editor only. Never save the converted scene or the temporary URP settings.
    public sealed partial class LargeWorldProductStudy
    {
        const int W = 1280, H = 720;
        const string ScenePath = "Assets/Developer/H2Probe/LargeWorld.unity";
        readonly string root;
        readonly bool interactiveJob;

        LargeWorldProductStudy()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-lwJob");
            interactiveJob = index >= 0;
            string id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            if (interactiveJob)
            {
                Check(index + 1 < args.Length && Guid.TryParseExact(args[index+1], "N", out _)
                    && six && !timing && !switches, "Invalid LargeWorld worker request");
                id = args[index+1];
            }
            root = (interactiveJob ? "TestResults/LargeWorldJobs/" : "TestResults/LargeWorldProduct/") + id;
        }
        readonly bool brg = Environment.GetCommandLineArgs().Contains("-productBrg");
        readonly bool latency = Environment.GetCommandLineArgs().Contains("-productGpuLag");
        readonly bool timing = Environment.GetCommandLineArgs().Contains("-productTiming") ||
            Environment.GetCommandLineArgs().Contains("-productGpuLag");
        readonly bool controls = Environment.GetCommandLineArgs().Contains("-productControls");
        int variant;
        bool layers => controls ? (variant & 1) != 0 : Environment.GetCommandLineArgs().Contains("-productLayers");
        bool observe = true;
        StreamWriter receipts;
        const string ScanHeader = DepthRecordColumns.Scan;
        Camera camera;
        MeshRenderer red, blue;
        RenderTexture target;
        H2BrgProbe probe;
        readonly DepthPass depth = new() { renderPassEvent = RenderPassEvent.AfterRenderingOpaques };
        string mode;
        readonly bool six = Environment.GetCommandLineArgs().Contains("-productSix");
        readonly bool switches = Environment.GetCommandLineArgs().Contains("-productSwitch");
        static readonly DepthFormat[] SwitchFormats = {
            DepthFormat.Depth_32_Stencil_8, DepthFormat.Depth_16, DepthFormat.Depth_24_Stencil_8,
            DepthFormat.Depth_32, DepthFormat.Default, DepthFormat.Depth_24, DepthFormat.Depth_16_Stencil_8
        };
        readonly bool depthOnly32 = Environment.GetCommandLineArgs().Contains("-productDepthOnly32");
        readonly bool cubeAudit = Environment.GetCommandLineArgs().Contains("-productCubeAudit");
        readonly bool pair32 = Environment.GetCommandLineArgs().Contains("-productTimingPair32");
        readonly bool residentReplay = Environment.GetCommandLineArgs().Contains("-productResidentReplay");
        double phaseThreshold = DepthErrorMetric.Primary;
        readonly bool matchedLegacy = Environment.GetCommandLineArgs().Contains("-productMatchedLegacy");
        int staticCount;
        int flushedTimingBatches;
        bool radial => !mode.StartsWith("standard", StringComparison.Ordinal);
        static readonly string[] OriginalModes = { "standard", "d24", "d32" };
        static readonly string[] SixModes = { "standard", "d16", "d24", "d32", "standard24", "standard16" };
        bool recordedFormat;
        GraphicsFormat selectedAttachment, selectedTexture;
        bool ExpectedRange(Vector4 range)
        {
            if (!radial) return range.z >= 0;
            if (!OmniCameraDepthSampling.UseH2)
                return mode == "d24" ? range.z > 0 && range.w > 0 : range == Vector4.zero;
            return range.z == OmniCameraDepthSampling.H2Encoding(format) && range.w > 0;
        }
        GraphicsFormat format => mode switch
        {
            "standard16" or "d16" => GraphicsFormat.D16_UNorm,
            "standard24" or "d24" => GraphicsFormat.D24_UNorm_S8_UInt,
            "standard" or "d32" when depthOnly32 => GraphicsFormat.D32_SFloat,
            _ => GraphicsFormat.D32_SFloat_S8_UInt
        };

        sealed class AttachmentSubstitutionException : Exception { }

        void RecordFormat(string state)
        {
            if (!(six || matchedLegacy) || recordedFormat) return;
            recordedFormat = true;
            string path = root + "/formats.csv";
            if (!File.Exists(path))
                File.WriteAllText(path, "mode,brg,requested,selected,texture,target,active,rangeTag,rangeStep,state\n");
            string record = FormattableString.Invariant(
                $"{mode},{brg && radial},{format},{selectedAttachment},{selectedTexture},{(target ? target.depthStencilFormat : GraphicsFormat.None)},{depth.actual},{depth.range.z:R},{depth.range.y:R},{state}");
            if (timing)
            {
                string previous = File.ReadLines(path).SingleOrDefault(line => line.StartsWith(mode + ",", StringComparison.Ordinal));
                if (previous != null)
                {
                    Check(previous == record, "Inconsistent pair and full-scene depth formats: " + mode);
                    return;
                }
            }
            File.AppendAllText(path, record + "\n");
        }

        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        const string Pending = "Omni.LargeWorldProduct.Pending";
        [InitializeOnLoadMethod]
        static void Resume()
        {
            if (Application.isBatchMode && SessionState.GetBool(Pending, false))
                EditorApplication.delayCall += Start;
        }

        public static void Run()
        {
            Check(Application.isBatchMode, "Dedicated batch editor required");
            SessionState.SetBool(Pending, true);
            Resume();
        }

        static void Start()
        {
            if (!SessionState.GetBool(Pending, false)) return;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var study = new LargeWorldProductStudy();
            OmniRenderingModeSettings.Suspend();
            if (study.brg) Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.SetBatchManifestOwnerForTests(true);
            var steps = study.Measure();
            // A six-mode phase sweep renders four images per viewpoint, 128 times per gap.
            bool phaseSweep = study.six && Environment.GetCommandLineArgs().Contains("-productPhase");
            double started = EditorApplication.timeSinceStartup;
            double deadline = started + (phaseSweep ? 1080 : study.timing ? 900 : 360);
            // Only an audited, flushed batch counts as progress. Large scenes also have a hard cap.
            int lastBatch = 0;
            void Tick()
            {
                int result = 0;
                try
                {
                    SessionState.EraseBool(Pending);
                    if (study.interactiveJob && File.Exists(study.root + "/stop"))
                    {
                        File.WriteAllText(study.root + "/cancelled.txt", DateTime.UtcNow.ToString("O"));
                        Debug.Log("LargeWorld product cancelled " + study.root);
                    }
                    else
                    {
                    Check(EditorApplication.timeSinceStartup < deadline,
                        $"Product depth study timeout at {study.mode}, objects={study.staticCount}, batches={lastBatch}");
                    if (steps.MoveNext())
                    {
                        if (study.flushedTimingBatches != lastBatch)
                        {
                            lastBatch = study.flushedTimingBatches;
                            if (study.staticCount >= 100000)
                                deadline = Math.Min(started + 2100, EditorApplication.timeSinceStartup + 900);
                        }
                        EditorApplication.QueuePlayerLoopUpdate();
                        return;
                    }
                    File.WriteAllText(study.root + "/completed.txt", DateTime.UtcNow.ToString("O"));
                    Debug.Log("LargeWorld product saved " + study.root);
                    }
                }
                catch (Exception e) { Debug.LogException(e); result = 1; }
                EditorApplication.update -= Tick;
                try { (steps as IDisposable)?.Dispose(); }
                finally
                {
                    if (study.brg) Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.SetBatchManifestOwnerForTests(false);
                    OmniRenderingModeSettings.Resume();
                    EditorApplication.Exit(result);
                }
            }
            EditorApplication.update += Tick;
        }

        sealed class DepthPass : ScriptableRenderPass
        {
            public RTHandle output;
            public GraphicsFormat actual;
            public Vector4 range;
            public int count;
            sealed class Data { public TextureHandle source; public DepthPass pass; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var source = frame.Get<UniversalResourceData>().activeDepthTexture;
                actual = graph.GetRenderTargetInfo(source).format;
                var c = frame.Get<UniversalCameraData>().camera;
                range = RadialGlobalRenderSystem.TryGetSharedCameraPacket(c.GetEntityId(), out var packet)
                    ? packet.LinearDepthRange : Vector4.zero;
                using var builder = graph.AddRasterRenderPass<Data>("LargeWorld opaque depth", out var data);
                data.source = source;
                data.pass = this;
                builder.UseTexture(source, AccessFlags.Read);
                builder.SetRenderAttachment(graph.ImportTexture(output), 0, AccessFlags.Write);
                builder.SetRenderFunc((Data d, RasterGraphContext ctx) =>
                {
                    Blitter.BlitTexture(ctx.cmd, d.source, new Vector4(1, 1, 0, 0), 0, false);
                    d.pass.count++;
                });
            }
        }

        void Enqueue(ScriptableRenderContext context, Camera c)
        {
            if (observe && c == camera) c.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(depth);
        }

        IEnumerator Measure()
        {
            var flags = Environment.GetCommandLineArgs();
            if (switches)
                Check(!six && layers && !matchedLegacy && !timing && !controls &&
                    OmniCameraDepthSampling.UseH2 == !flags.Contains("-omniLegacyDepth") &&
                    !flags.Any(f => f.StartsWith("-product",StringComparison.Ordinal) &&
                        f is not ("-productSwitch" or "-productLayers" or "-productBrg" or "-productUnlit")), "Unexpected switch flags");
            Check(!(depthOnly32 || pair32) || (six && timing && !latency), "D32 variants require productSix timing");
            Check(!cubeAudit || (six && timing && !latency && !brg && !pair32 && !depthOnly32 &&
                !flags.Contains("-productStaticCount")), "Cube audit requires the authored Renderer timing scene");
            if (flags.Contains("-productE05") || flags.Contains("-productE01"))
            {
                Check(six && flags.Contains("-productPhase") &&
                    flags.Count(f => f is "-productE05" or "-productE01") == 1, "Choose one supplemental phase threshold");
                phaseThreshold = flags.Contains("-productE05") ? DepthErrorMetric.Practical : DepthErrorMetric.HighQuality;
            }
            Check(!residentReplay || (six && brg && layers && flags.Contains("-productMotion") && !flags.Contains("-productRotate")),
                "Resident replay requires six-mode translated BRG motion with layers");
            int countArg = Array.IndexOf(flags,"-productStaticCount");
            if (countArg >= 0)
                Check(timing && !latency && (six || matchedLegacy) &&
                    countArg == Array.LastIndexOf(flags,"-productStaticCount") && countArg+1 < flags.Length &&
                    int.TryParse(flags[countArg+1],out staticCount) && staticCount is 1000 or 10000 or 100000 or 1000000,
                    "Expected a supported static timing count");
            if (matchedLegacy)
                Check(!six && timing && !latency && !controls && !OmniCameraDepthSampling.UseH2,
                    "Matched legacy requires legacy depth and product timing only");
            if (H2BrgProbe.MeasureStages)
                Check(brg && six && timing && !latency && !pair32 && !depthOnly32 && layers &&
                    H2BrgProbe.MeasureCost && staticCount > 0, "Stage study requires static six-mode BRG timing and costs");
            if (six)
                Check(!latency && !controls && OmniCameraDepthSampling.UseH2 &&
                    flags.Count(a => a is "-productPhase" or "-productReach" or "-productMotion" or "-productTiming" or "-productGrid") <= 1 &&
                    (!flags.Contains("-productQuick") || flags.Contains("-productReach") || flags.Contains("-productGrid")) &&
                    !(flags.Contains("-productUnlit") && flags.Contains("-productEmission")) &&
                    ((!flags.Contains("-productFar") && !flags.Contains("-productEmission") && !flags.Contains("-productUnlit")) ||
                        flags.Contains("-productGrid") && !flags.Contains("-productQuick")) &&
                    (!flags.Contains("-productMotionGaps") || flags.Contains("-productMotion")) &&
                    (!flags.Contains("-productRotate") || flags.Contains("-productMotion")) &&
                    (!flags.Contains("-productPhaseDistance") || flags.Contains("-productPhase")) &&
                    (!flags.Contains("-productScaled") || flags.Contains("-productGrid") || flags.Contains("-productPhaseDistance")) &&
                    !Environment.GetCommandLineArgs().Any(a => a.StartsWith("-product", StringComparison.Ordinal) &&
                        a is not ("-productSix" or "-productPhase" or "-productReach" or "-productQuick" or "-productLayers" or
                            "-productBrg" or "-productTiming" or "-productMotion" or "-productMotionGaps" or "-productGrid" or "-productCubeAudit" or
                            "-productFar" or "-productEmission" or "-productUnlit" or "-productRotate" or "-productScaled" or "-productPhaseDistance" or "-productStaticCount" or "-productDepthOnly32" or "-productTimingPair32" or "-productE05" or "-productE01" or "-productResidentReplay")),
                    "Choose one six-mode run: fixed, phase, reach, grid, motion or timing");
            Directory.CreateDirectory(root + "/matched");
            Debug.Log("LargeWorld product recording " + root);
            string suffix = switches ? "-switch" : pair32 ? "-pair32" : six ? "-six" : matchedLegacy ? "-matched-legacy" : "";
            if (H2BrgProbe.MeasureStages) suffix = "-stages-d32";
            File.WriteAllText(root + "/device.txt", $"{Application.unityVersion} {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName} H2={OmniCameraDepthSampling.UseH2} BRG={brg} timing={timing} metric={DepthErrorMetric.Name(phaseThreshold)}-v2{suffix}\n");
            if (residentReplay) File.AppendAllText(root + "/device.txt","residentReplay=True\n");
            if (timing && !latency) File.AppendAllText(root + "/device.txt","visibility=instances-v1\n");
            using var json = receipts = new StreamWriter(root + "/frames.jsonl") { AutoFlush = true };
            using var metrics = timing ? new StreamWriter(root + (latency ? "/gpu-lag.csv" : "/timing.csv")) : null;
            metrics?.WriteLine(latency ? "mode,brg,objects,cameraId,issue,frame,poll,age,outerBlocks,outerNs,innerBlocksNext,innerMsNext" : "mode,brg,objects,motion,round,frame,cpuMs,gpuMs,gpuBlocks,gcBytes,rendererScans,relativeUploads,relativeBytes,h2Bytes,residentUpdates,fullUploads,poses,visible,commands,owned,residents,generation,sequence,cameraId");
            var source = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var template = source.rendererDataList.ToArray().OfType<UniversalRendererData>().First();
            var previous = QualitySettings.renderPipeline;
            bool asyncShaders = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            depth.output = RTHandles.Alloc(W, H, GraphicsFormat.R32_SFloat);
            RenderPipelineManager.beginCameraRendering += Enqueue;
            try
            {
                for (variant = 0; variant < (controls ? 4 : 1); variant++)
                foreach (bool full in timing ? new[] { false, true } : new[] { false })
                foreach (string name in six && flags.Contains("-productGrid")
                    ? SixModes.OrderByDescending(m => m == "standard16").ToArray() : six ? SixModes : OriginalModes)
                {
                    if (pair32 && name is not ("standard" or "d32")) continue;
                    if (H2BrgProbe.MeasureStages && (!full || name != "d32")) continue;
                    if (cubeAudit && (!full || name is not ("standard24" or "d24"))) continue;
                    if (switches && name != "d32") continue;
                    mode = name;
                    if (interactiveJob) File.WriteAllText(root + "/progress.txt", $"{Array.IndexOf(SixModes,name)+1}/6  {name}");
                    recordedFormat = false;
                    depth.actual = selectedAttachment = selectedTexture = GraphicsFormat.None;
                    depth.range = Vector4.zero;
                    if (six && !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render))
                    {
                        RecordFormat("UnsupportedRenderFormat");
                        continue;
                    }
                    if (controls && name == "standard") continue;
                    if (Environment.GetCommandLineArgs().Contains("-productThickness") && name != "d32") continue;
                    var pipeline = Object.Instantiate(source);
                    var renderer = Object.Instantiate(template);
                    var renderers = new UniversalRendererData[switches ? SwitchFormats.Length : 1];
                    renderers[0] = renderer;
                    try
                    {
                        pipeline.hideFlags = renderer.hideFlags = HideFlags.HideAndDontSave;
                        renderer.renderingMode = RenderingMode.ForwardPlus;
                        renderer.depthPrimingMode = DepthPrimingMode.Disabled;
                        renderer.depthAttachmentFormat = (DepthFormat)format;
                        renderer.depthTextureFormat = six || matchedLegacy || switches ? (DepthFormat)format : DepthFormat.Depth_32;
                        if (six || matchedLegacy)
                        {
                            selectedAttachment = (GraphicsFormat)renderer.depthAttachmentFormat;
                            selectedTexture = (GraphicsFormat)renderer.depthTextureFormat;
                            if (selectedAttachment != format || selectedTexture != format)
                            {
                                Check(!matchedLegacy, $"Legacy renderer substituted {format}");
                                RecordFormat("RendererSubstitution");
                                continue;
                            }
                        }
                        renderer.tileOnlyMode = false;
                        pipeline.msaaSampleCount = 1;
                        pipeline.renderScale = 1;
                        pipeline.gpuResidentDrawerEnableOcclusionCullingInCameras = false;
                        using (var settings = new SerializedObject(pipeline))
                        {
                            var list = settings.FindProperty("m_RendererDataList");
                            list.arraySize = renderers.Length;
                            for (int i = 0; i < renderers.Length; i++)
                            {
                                if (i > 0 && SwitchSupported(SwitchFormats[i]))
                                {
                                    var copy = renderers[i] = Object.Instantiate(renderer);
                                    copy.hideFlags = HideFlags.HideAndDontSave;
                                    copy.depthAttachmentFormat = SwitchFormats[i];
                                    copy.depthTextureFormat = SwitchFormats[i];
                                }
                                // Keep unsupported slots valid for URP but never select them.
                                list.GetArrayElementAtIndex(i).objectReferenceValue = renderers[i] ?? renderer;
                            }
                            settings.FindProperty("m_DefaultRendererIndex").intValue = 0;
                            settings.ApplyModifiedPropertiesWithoutUndo();
                        }
                        QualitySettings.renderPipeline = pipeline;
                        if (cubeAudit) Debug.Log($"Cube audit {mode} opening");
                        double authored = Open(full);
                        if (six && double.IsNaN(authored)) continue;
                        using var packet = RadialGlobalRenderSystem.RegisterAdditionalSharedCameraPacketTargetProvider(
                            () => RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.GlobalShaderPacket);
                        using var owner = probe = new H2BrgProbe(brg && radial);
                        owner.RegisterScene(camera);
                        if (switches)
                        {
                            red.gameObject.layer = 0;
                            blue.gameObject.layer = 1;
                            camera.cullingMask = 3;
                            if (Environment.GetCommandLineArgs().Contains("-productUnlit"))
                                File.AppendAllText(root + "/device.txt", $"switch shader={UseUnlitPlates().name}\n");
                            bool backFirst = flags.Contains("-switchBackFirst");
                            red.sharedMaterial.renderQueue = backFirst ? 2010 : 2000;
                            blue.sharedMaterial.renderQueue = backFirst ? 2000 : 2010;
                            File.AppendAllText(root + "/device.txt", $"switch backFirst={backFirst}\n");
                            probe.PrepareMaterials(red.sharedMaterial,blue.sharedMaterial);
                            if (brg) MeasureRebuild();
                        }
                        yield return null;
                        var search = switches ? SwitchStudy(renderers) :
                            Environment.GetCommandLineArgs().Contains("-productThickness") ? ThicknessStudy(authored) :
                            Environment.GetCommandLineArgs().Contains("-productPhase") ? PhaseSearch() :
                            controls ? ControlScan(authored) : timing ? TimeFrames(metrics) : Environment.GetCommandLineArgs().Contains("-productReach") ? Reach() :
                            Environment.GetCommandLineArgs().Contains("-productMotion") ? Motion(authored) :
                            Environment.GetCommandLineArgs().Contains("-productGrid") ? Grid() : SearchThresholds(authored);
                        using var scope = search as IDisposable;
                        while (true)
                        {
                            try { if (!search.MoveNext()) break; }
                            catch (AttachmentSubstitutionException) when (six) { break; }
                            yield return null;
                        }
                    }
                    finally
                    {
                        if (cubeAudit) Debug.Log($"Cube audit {mode} cleanup");
                        if (camera) camera.targetTexture = null;
                        if (red && red.sharedMaterial && red.sharedMaterial.hideFlags == HideFlags.HideAndDontSave)
                            Object.DestroyImmediate(red.sharedMaterial);
                        if (blue && blue.sharedMaterial && blue.sharedMaterial.hideFlags == HideFlags.HideAndDontSave)
                            Object.DestroyImmediate(blue.sharedMaterial);
                        if (target) Object.DestroyImmediate(target);
                        QualitySettings.renderPipeline = previous;
                        Object.DestroyImmediate(pipeline);
                        foreach (var item in renderers) if (item) Object.DestroyImmediate(item);
                    }
                    yield return null;
                }
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = asyncShaders;
                RenderPipelineManager.beginCameraRendering -= Enqueue;
                depth.output.Release();
            }
        }

        double? rebuildMs;

        void MeasureRebuild()
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            probe.Rebuild();
            rebuildMs = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000d / System.Diagnostics.Stopwatch.Frequency;
        }

        Shader UseUnlitPlates()
        {
            var shader = Shader.Find("Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit");
            Check(shader && shader.isSupported && !ShaderUtil.ShaderHasError(shader), "Unavailable product Unlit");
            foreach (var plate in new[] { red,blue })
            {
                var mat = plate.sharedMaterial;
                mat.shader = shader;
                mat.SetColor("_BaseColor", plate == red ? Color.red : Color.blue);
            }
            return shader;
        }

        double Open(bool full)
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var parent = roots.Single(o => o.name == "PrecisionProbe").transform;
            camera = roots.Single(o => o.name == "Main Camera").GetComponent<Camera>();
            camera.enabled = false;
            Check(parent.position == camera.transform.position && parent.position.x == 999980, "Changed LargeWorld origin");
            var shift = camera.GetComponent("FloatingOriginShift");
            Check(shift && shift.GetType().GetMethod("ShiftIfNeeded")?.Invoke(shift, null) is true &&
                parent.position == Vector3.zero && camera.transform.position == Vector3.zero, "LargeWorld origin shift failed");
            red = parent.Find("Red_5e4_1e-6").GetComponent<MeshRenderer>();
            blue = parent.Find("Blue_5e4_1e-6").GetComponent<MeshRenderer>();
            if (!full || staticCount > 0)
                foreach (var r in roots.SelectMany(o => o.GetComponentsInChildren<Renderer>(true)))
                    if (r != red && r != blue) r.gameObject.SetActive(false);
            double authored = (double)blue.transform.localPosition.x - red.transform.localPosition.x;
            Check(red.transform.localPosition.x == 50000 && authored == .05078125, "Changed LargeWorld plates");
            origin = red.transform.localPosition;
            dimensions = red.transform.localScale;
            distance = origin.x;
            if (full && staticCount > 0)
            {
                // Keep both authored plates as controls. Distribute the remaining static
                // plates on a square in view, with equal coverage across object counts.
                int side = (int)Math.Ceiling(Math.Sqrt(staticCount-2));
                float pitch = 36000f / side;
                float factor = .75f * pitch / red.bounds.size.y;
                for (int i=0;i<staticCount-2;i++)
                {
                    var clone = Object.Instantiate((i%2==0 ? red : blue).gameObject,parent,false).transform;
                    clone.localPosition = new Vector3(50000,(i%side+.5f)*pitch-18000,(i/side+.5f)*pitch-18000);
                    clone.localScale = dimensions * factor;
                }
            }
            if (radial) H2SceneSetup.Convert(scene);
            if (radial)
            {
                var logical = red.GetComponent<Omni.Logical.Transform>();
                logical.LocalPosition.X.TryToDouble(out double x);
                Debug.Log($"Product initial logicalX={x} pose={red.transform.position} scale={red.transform.lossyScale} camera={camera.transform.position} rotation={camera.transform.rotation}");
            }
            Check(radial == (camera.GetComponent<RadialCamera>() != null), "Unexpected camera type");
            foreach (var p in new[] { red, blue })
            {
                p.sharedMaterial = new Material(p.sharedMaterial) { hideFlags = HideFlags.HideAndDontSave };
                Check(p.sharedMaterial.shader.isSupported && !ShaderUtil.ShaderHasError(p.sharedMaterial.shader), "Plate shader unsupported");
            }
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.allowMSAA = camera.allowHDR = camera.useOcclusionCulling = false;
            camera.aspect = (float)W / H;
            var data = camera.GetUniversalAdditionalCameraData();
            data.SetRenderer(0);
            data.renderPostProcessing = false;
            data.antialiasing = AntialiasingMode.None;
            target = new RenderTexture(new RenderTextureDescriptor(W, H) {
                graphicsFormat = GraphicsFormat.R8G8B8A8_SRGB, depthStencilFormat = format, msaaSamples = 1 });
            bool created = target.Create();
            if (six && (!created || target.depthStencilFormat != format))
            {
                RecordFormat(created ? "TargetSubstitution" : "TargetCreationFailed");
                return double.NaN;
            }
            Check(created && target.depthStencilFormat == format && SystemInfo.usesReversedZBuffer, "Depth format unavailable");
            camera.targetTexture = target;
            File.AppendAllText(root + "/device.txt", $"{mode} {Application.unityVersion} {SystemInfo.graphicsDeviceVersion} {red.sharedMaterial.shader.name} {blue.sharedMaterial.shader.name} near={camera.nearClipPlane} far={camera.farClipPlane}\n");
            return authored;
        }

        static GraphicsFormat SwitchTarget(DepthFormat request) => request == DepthFormat.Default
            ? CoreUtils.GetDefaultDepthStencilFormat() : (GraphicsFormat)request;

        static bool SwitchSupported(DepthFormat request) =>
            SystemInfo.IsFormatSupported(SwitchTarget(request),GraphicsFormatUsage.Render);

        IEnumerator SwitchStudy(UniversalRendererData[] renderers)
        {
            var targets = new RenderTexture[renderers.Length];
            var formats = new System.Collections.Generic.List<int>();
            var reference = new System.Collections.Generic.Dictionary<float,(Vector4 range, Hash128 color, Hash128 depth)>();
            var primary = camera;
            Camera secondary = null;
            var original = target;
            using var report = new StreamWriter(root + "/switches.csv") { AutoFlush = true };
            using var coverage = new StreamWriter(root + "/switch-coverage.csv") { AutoFlush = true };
            coverage.WriteLine("draw,scenario,request,frame,camera,red,blue,written,invalid,minDepth,maxDepth,owned,commands,sequence,relativeBytes,h2Bytes,generation,rebuildMs,renderCpuMs");
            int draw = 0;
            report.WriteLine("previous,request,selected,texture,target,active,tag,step,frame,camera,brg,visiblePixels,colorHash,depthHash,state,scenario,rendererSlot");
            try
            {
                for (int i=0;i<renderers.Length;i++)
                {
                    var r = renderers[i];
                    var request = SwitchFormats[i];
                    // Legacy control isolates first-draw behaviour on the same D32 attachments.
                    if (!OmniCameraDepthSampling.UseH2 && request is not
                        (DepthFormat.Depth_32 or DepthFormat.Depth_32_Stencil_8 or DepthFormat.Default))
                        continue;
                    if (!r)
                    {
                        report.WriteLine($",{request},,,,,,,,,,,,,UnsupportedRenderFormat,availability,{i}");
                        continue;
                    }
                    if (r.depthAttachmentFormat!=request || r.depthTextureFormat!=request)
                    {
                        report.WriteLine($",{request},{r.depthAttachmentFormat},{r.depthTextureFormat},,,,,,,,,,,RendererSubstitution,availability,{i}");
                        continue;
                    }
                    var desc = original.descriptor;
                    desc.depthStencilFormat = SwitchTarget(request);
                    var rt = targets[i] = new RenderTexture(desc);
                    if (!rt.Create() || rt.depthStencilFormat != SwitchTarget(request))
                    {
                        report.WriteLine($",{request},{r.depthAttachmentFormat},{r.depthTextureFormat},{rt.depthStencilFormat},,,,,,,,,,TargetUnavailable,availability,{i}");
                        continue;
                    }
                    formats.Add(i);
                }
                Check(formats.Count>=2,"No supported switch pair");
                if (Environment.GetCommandLineArgs().Contains("-switchStart16"))
                {
                    Check(formats.Remove(1),"D16 unavailable");
                    formats.Insert(0,1);
                }
                int last = -1;
                System.Collections.Generic.IEnumerable<(string scenario,Camera view,int index,int slot)> Schedule()
                {
                    foreach (int from in formats)
                    foreach (int to in formats)
                    {
                        if (from==to) continue;
                        if (last!=from) yield return ("renderer",primary,from,from);
                        yield return ("renderer",primary,to,to);
                    }
                    for (int cycle=0;cycle<2;cycle++)
                    {
                        secondary = Object.Instantiate(primary,primary.transform.parent);
                        secondary.enabled = false;
                        var listener = secondary.GetComponent<AudioListener>();
                        if (listener) listener.enabled = false;
                        string scenario = cycle==0 ? "alternate" : "recreate";
                        for (int i=0;i<formats.Count;i++)
                        {
                            int a = formats[i], b = formats[(i+1)%formats.Count];
                            yield return (scenario,primary,a,a);
                            yield return (scenario,secondary,b,b);
                            yield return (scenario,primary,a,a);
                        }
                        secondary.targetTexture = null;
                        Object.DestroyImmediate(secondary.gameObject);
                        secondary = null;
                    }
                    // Change the same in-memory Renderer Data without changing the slot.
                    foreach (int i in formats.Where(i=>i!=0).Append(0))
                    {
                        renderers[0].depthAttachmentFormat = SwitchFormats[i];
                        renderers[0].depthTextureFormat = SwitchFormats[i];
                        yield return ("data",primary,i,0);
                    }
                    if (Environment.GetCommandLineArgs().Contains("-switchRebuild"))
                    {
                        Check(brg, "Rebuild requires product BRG");
                        for (int cycle=0;cycle<2;cycle++)
                        {
                            MeasureRebuild();
                            yield return ($"rebuild{cycle+1}",primary,0,0);
                        }
                        var oldRed = red.sharedMaterial;
                        var oldBlue = blue.sharedMaterial;
                        try
                        {
                            red.sharedMaterial = new Material(oldRed) { hideFlags = HideFlags.HideAndDontSave };
                            blue.sharedMaterial = new Material(oldBlue) { hideFlags = HideFlags.HideAndDontSave };
                            probe.PrepareMaterials(red.sharedMaterial,blue.sharedMaterial);
                            MeasureRebuild();
                            yield return ("rebuildMaterials",primary,0,0);
                        }
                        finally
                        {
                            if (red.sharedMaterial != oldRed) Object.DestroyImmediate(oldRed);
                            if (blue.sharedMaterial != oldBlue) Object.DestroyImmediate(oldBlue);
                        }
                        if (!Environment.GetCommandLineArgs().Contains("-productUnlit"))
                        {
                            int redQueue = red.sharedMaterial.renderQueue;
                            int blueQueue = blue.sharedMaterial.renderQueue;
                            var shader = UseUnlitPlates();
                            red.sharedMaterial.renderQueue = redQueue;
                            blue.sharedMaterial.renderQueue = blueQueue;
                            probe.PrepareMaterials(red.sharedMaterial,blue.sharedMaterial);
                            MeasureRebuild();
                            File.AppendAllText(root + "/device.txt", $"rebuildUnlit shader={shader.name}\n");
                            // A different lighting model may change colour but must still cover the plates.
                            reference.Clear();
                            yield return ("rebuildUnlit",primary,0,0);
                        }
                    }
                }
                string firstFailure = null;
                int priorGeneration = -1;
                foreach (var (scenario,view,index,slot) in Schedule())
                {
                    camera = view;
                    var wrappers = camera.GetUniversalAdditionalCameraData();
                    var request = SwitchFormats[index];
                    var r = renderers[slot];
                    target = targets[index];
                    camera.targetTexture = target;
                    wrappers.SetRenderer(slot);
                    Check(wrappers.scriptableRenderer != null && r.depthAttachmentFormat==request &&
                        r.depthTextureFormat==request,"Unexpected renderer selection");
                    for (int frame=0;frame<2;frame++)
                    {
                        int before = depth.count;
                        var receipt = probe.Render(camera,red,blue);
                        Check(depth.count == before+1, "Missing depth pass on switch");
                        var color = AsyncGPUReadback.Request(target,0);
                        var z = AsyncGPUReadback.Request(depth.output.rt,0);
                        color.WaitForCompletion();
                        z.WaitForCompletion();
                        Check(!color.hasError && !z.hasError,"Switch readback failed");
                        var pixels = color.GetData<Color32>();
                        int redCount = 0, blueCount = 0;
                        for (int j=0;j<pixels.Length;j++)
                        {
                            if (IsRed(pixels[j])) redCount++;
                            else if (IsBlue(pixels[j])) blueCount++;
                        }
                        int visible = redCount + blueCount;
                        var ch = Hash128.Compute(pixels);
                        var values = z.GetData<float>();
                        var zh = Hash128.Compute(values);
                        int written = 0, invalid = 0;
                        float min = 1, max = 0;
                        for (int j=0;j<values.Length;j++)
                        {
                            float value = values[j];
                            if (value == 0) continue;
                            if (!(value > 0 && value <= 1)) { invalid++; continue; }
                            min = Math.Min(min,value);
                            max = Math.Max(max,value);
                            written++;
                        }
                        string bounds = written == 0 ? "," : $"{min:R},{max:R}";
                        coverage.WriteLine($"{draw++},{scenario},{request},{frame},{receipt.cameraId},{redCount},{blueCount},{written},{invalid},{bounds},{receipt.owned},{receipt.commands},{receipt.sequence},{receipt.relativeBytes},{receipt.h2Bytes},{receipt.generation},{rebuildMs:R},{receipt.cpuMs:R}");
                        rebuildMs = null;
                        if (scenario.StartsWith("rebuild",StringComparison.Ordinal))
                            Check(frame == 0 ? receipt.generation != priorGeneration : receipt.generation == priorGeneration,
                                "Unexpected BRG generation after rebuild");
                        priorGeneration = receipt.generation;
                        float tag = target.depthStencilFormat switch
                        {
                            GraphicsFormat.D16_UNorm or GraphicsFormat.D16_UNorm_S8_UInt => -3,
                            GraphicsFormat.D24_UNorm or GraphicsFormat.D24_UNorm_S8_UInt => -1,
                            GraphicsFormat.D32_SFloat or GraphicsFormat.D32_SFloat_S8_UInt => -2,
                            _ => 0
                        };
                        bool encodingMatches = OmniCameraDepthSampling.UseH2
                            ? tag < 0 && depth.range.z == tag && depth.range.w > 0 && depth.range.y > 0
                            : tag == -2 && depth.range.Equals(Vector4.zero) && receipt.h2Bytes == 0;
                        var state = depth.actual != target.depthStencilFormat ? "AttachmentSubstitution" :
                            invalid != 0 ? "InvalidDepth" :
                            visible < 100 || written < 100 ? "MissingPlates" :
                            !encodingMatches ? "UnexpectedEncoding" :
                            reference.TryGetValue(tag,out var prior) &&
                                (!prior.range.Equals(depth.range) || ch!=prior.color || zh!=prior.depth) ? "ChangedOutput" : "Matched";
                        string previous = last<0 ? "" : SwitchFormats[last].ToString();
                        report.WriteLine($"{previous},{request},{r.depthAttachmentFormat},{r.depthTextureFormat},{target.depthStencilFormat},{depth.actual},{depth.range.z:R},{depth.range.y:R},{frame},{receipt.cameraId},{receipt.brg},{visible},{ch},{zh},{state},{scenario},{slot}");
                        if (state!="Matched")
                        {
                            firstFailure ??= $"Depth switch {previous} -> {request} frame {frame}: {state}";
                            Debug.Log($"Switch diagnostic {scenario} {frame}: visible={visible}, depth={written}, receipt={JsonUtility.ToJson(receipt)}");
                            Export(root + $"/switch-{scenario}-{index}-{frame}",pixels.ToArray());
                        }
                        else reference[tag] = (depth.range,ch,zh);
                        yield return null;
                    }
                    last = index;
                }
                Check(firstFailure==null,firstFailure);
            }
            finally
            {
                if (secondary) Object.DestroyImmediate(secondary.gameObject);
                camera = primary;
                camera.targetTexture = target = original;
                camera.GetUniversalAdditionalCameraData().SetRenderer(0);
                foreach (var rt in targets) if (rt) Object.DestroyImmediate(rt);
            }
        }

        // Isolate recorder latency from actual performance measurements. Each outer marker
        // is issued once per series. The ordinary inner marker still runs on every render.
        IEnumerator ObserveGpuLatency(MeshRenderer[] targets, StreamWriter output)
        {
            const int samples = 96, delay = 12;
            var markers = new UnityEngine.Profiling.CustomSampler[samples];
            var recorders = new UnityEngine.Profiling.Recorder[samples];
            var frames = new int[samples];
            var inner = new H2BrgProbe.Sample[samples];
            var observations = new (int blocks, long ns, int age)[samples, delay];
            using var commands = new CommandBuffer();
            try
            {
                for (int i = 0; i < samples; i++)
                {
                    markers[i] = UnityEngine.Profiling.CustomSampler.Create("Omni.H2.Latency." + i, true);
                    recorders[i] = markers[i].GetRecorder();
                    Check(recorders[i].isValid, "No GPU latency recorder");
                    recorders[i].enabled = true;
                }
                int last = Time.frameCount;
                for (int i = -delay; i < samples + delay; i++)
                {
                    while (last == Time.frameCount) yield return null;
                    last = Time.frameCount;
                    for (int j = Math.Max(0, i - delay); j < Math.Min(i, samples); j++)
                    {
                        var recorder = recorders[j];
                        observations[j, i - j - 1] = (recorder.gpuSampleBlockCount,
                            recorder.gpuElapsedNanoseconds, last - frames[j]);
                    }
                    bool issue = i >= 0 && i < samples;
                    if (issue)
                    {
                        frames[i] = last;
                        commands.Clear();
                        commands.BeginSample(markers[i]);
                        Graphics.ExecuteCommandBuffer(commands);
                    }
                    try
                    {
                        var result = probe.Render(camera, targets);
                        if (i > 0 && i <= samples) inner[i - 1] = result;
                    }
                    finally
                    {
                        if (issue)
                        {
                            commands.Clear();
                            commands.EndSample(markers[i]);
                            Graphics.ExecuteCommandBuffer(commands);
                        }
                    }
                }
            }
            finally
            {
                foreach (var recorder in recorders)
                    if (recorder != null) recorder.enabled = false;
            }

            for (int i = 0; i < samples; i++)
            for (int j = 0; j < delay; j++)
            {
                var point = observations[i, j];
                var sample = inner[i];
                output.WriteLine(FormattableString.Invariant($"{mode},{sample.brg},{targets.Length},{sample.cameraId},{i},{frames[i]},{j+1},{point.age},{point.blocks},{point.ns},{sample.previousGpuBlocks},{sample.previousGpuMs:R}"));
            }
            output.Flush();
        }

        IEnumerator TimeFrames(StreamWriter output)
        {
            var targets = camera.gameObject.scene.GetRootGameObjects()
                .SelectMany(o => o.GetComponentsInChildren<MeshRenderer>()).Where(r => r.enabled).ToArray();
            Check(targets.Contains(red) && targets.Contains(blue), "Missing timing pair");
            if (staticCount > 0) Check(targets.Length == 2 || targets.Length == staticCount,"Unexpected static population");
            var logical = camera.GetComponent<Omni.Logical.Transform>();
            var rotation = camera.transform.rotation;
            probe.PrepareMaterials(targets.Select(r => r.sharedMaterial).Distinct().ToArray());
            observe = true;
            int before = depth.count;
            probe.Render(camera, targets);
            RecordFormat(depth.count != before + 1 ? "MissingDepthPass" : depth.actual != format ?
                "AttachmentSubstitution" : !ExpectedRange(depth.range) ? "UnexpectedEncoding" : "Matched");
            if (six && depth.count == before + 1 && depth.actual != format)
                throw new AttachmentSubstitutionException();
            Check(depth.count == before+1 && depth.actual == format &&
                ExpectedRange(depth.range),
                $"Invalid timing attachment {depth.actual} {depth.range}");
            observe = false;
            // Reject timing of a culled or empty scene. Synchronous readback is outside the timed loop.
            probe.Render(camera, targets);
            var capture = AsyncGPUReadback.Request(target, 0);
            capture.WaitForCompletion();
            Check(!capture.hasError, "Timing visibility readback failed");
            var image = capture.GetData<Color32>();
            int colored = 0;
            for (int i = 0; i < image.Length; i++)
                if (IsRed(image[i]) || IsBlue(image[i])) colored++;
            Debug.Log($"Timing visibility {mode} objects={targets.Length} redOrBlue={colored}");
            Check(colored >= 100, $"No visible timing geometry for {mode}");
            if (cubeAudit)
            {
                AuditCubeVisibility(targets);
                yield break;
            }
            if (latency)
            {
                var diagnostic = ObserveGpuLatency(targets, output);
                try { while (diagnostic.MoveNext()) yield return null; }
                finally { (diagnostic as IDisposable)?.Dispose(); }
                yield break;
            }
            const int measured = 80, window = 12;
            var samples = new H2BrgProbe.Sample[measured];
            var markers = new UnityEngine.Profiling.CustomSampler[measured];
            var recorders = new UnityEngine.Profiling.Recorder[measured];
            var issued = new int[measured];
            var ages = new int[measured];
            var blocks = new int[measured];
            var ns = new long[measured];
            using var audit = new StreamWriter(root + "/gpu-frames.csv", true);
            using var visibility = new StreamWriter(root + "/visibility.csv", true);
            using var costs = H2BrgProbe.MeasureCost ? new StreamWriter(root + "/brg-cost.csv", true) : null;
            using var stages = H2BrgProbe.MeasureStages ? new StreamWriter(root + "/render-stages.csv") : null;
            stages?.WriteLine("mode,objects,motion,round,frame,cameraId,generation,sequence,issuedFrame,frequency,start,contextBegin,cameraBegin,cameraEnd,contextEnd,end");
            if (costs != null && costs.BaseStream.Length == 0)
                costs.WriteLine("mode,objects,motion,round,frame,cameraId,generation,sequence,residents,calculateMs,gatherMs,uploadMs,setDataMs,setDataCalls,transformCompleteMs,cullMs,cullCalls");
            if (visibility.BaseStream.Length == 0)
                visibility.WriteLine("mode,objects,motion,round,frame,cameraId,generation,sequence,slots,visibleInstances,controlPixels");
            if (audit.BaseStream.Length == 0)
                audit.WriteLine("mode,brg,objects,motion,round,frame,cameraId,issuedFrame,age,blocks,ns");
            try
            {
                for (int i = 0; i < measured; i++)
                {
                    markers[i] = UnityEngine.Profiling.CustomSampler.Create("Omni.H2.Timed." + i, true);
                    recorders[i] = markers[i].GetRecorder();
                    Check(recorders[i].isValid, "No GPU timing recorder");
                    recorders[i].enabled = true;
                }
                int last = Time.frameCount;
                for (int round = 0; round < 3; round++)
                foreach (string motion in new[] { "still", "translate", "rotate" })
                {
                    for (int f = -window; f < measured + window; f++)
                    {
                        while (last == Time.frameCount) yield return null;
                        last = Time.frameCount;
                        // A unique marker identifies the issue, including when the duration is zero.
                        // Poll before rendering. A duplicate is invalid, never a replacement.
                        for (int j = Math.Max(0, f-window); j < Math.Min(f, measured); j++)
                        {
                            var recorder = recorders[j];
                            int count = recorder.gpuSampleBlockCount;
                            if (count <= 0) continue;
                            if (blocks[j] == 0) ages[j] = last - issued[j];
                            blocks[j] += count;
                            ns[j] = blocks[j] == 1 ? recorder.gpuElapsedNanoseconds : -1;
                        }
                        if (f >= measured)
                        {
                            probe.Render(camera, targets);
                            continue;
                        }
                        if (f == -12 || motion != "still")
                        {
                            float x = motion == "translate" ? (f+12)*.002317f : 0;
                            var q = motion == "rotate" ? Quaternion.AngleAxis((f+12)*.0008f,Vector3.up)*rotation : rotation;
                            if (radial)
                            {
                                if (!Scalar.TryFromDouble(x, out var sx) ||
                                    !Omni.Logical.Quaternion.TryFromFloat4(q.x,q.y,q.z,q.w,out var orientation))
                                    throw new ArithmeticException();
                                if (f == -12 || motion == "translate")
                                    logical.LocalPosition = new Omni.Logical.Vector3(sx,Scalar.Zero,Scalar.Zero);
                                if (f == -12 || motion == "rotate") logical.LocalRotation = orientation;
                                logical.SyncUnityTransform();
                            }
                            else camera.transform.SetPositionAndRotation(new Vector3(x,0,0),q);
                        }
                        if (f < 0)
                        {
                            probe.Render(camera, targets);
                            continue;
                        }
                        issued[f] = last;
                        ages[f] = blocks[f] = 0;
                        ns[f] = -1;
                        samples[f] = probe.RenderTimed(camera, markers[f], targets);
                    }
                    for (int f = 0; f < measured; f++)
                    {
                        var s = samples[f];
                        if (stages != null)
                        {
                            var t = s.stages;
                            Check(t.order == 4, $"Unexpected SRP callback order {t.order} during {motion} {round}/{f}");
                            stages.WriteLine(FormattableString.Invariant($"{mode},{targets.Length},{motion},{round},{f},{s.cameraId},{s.generation},{s.sequence},{issued[f]},{System.Diagnostics.Stopwatch.Frequency},{t.start},{t.contextBegin},{t.cameraBegin},{t.cameraEnd},{t.contextEnd},{t.end}"));
                        }
                        if (costs != null && s.brg)
                        {
                            var c = s.cost;
                            double msPerTick = 1000d / System.Diagnostics.Stopwatch.Frequency;
                            Check(c.CullCalls == 1 && c.Calculate >= c.Gather && c.Upload >= c.SetData,
                                $"Invalid cost sample {mode} {motion} {round}/{f} culls={c.CullCalls}");
                            costs.WriteLine(FormattableString.Invariant($"{mode},{targets.Length},{motion},{round},{f},{s.cameraId},{s.generation},{s.sequence},{c.Residents},{(c.Calculate-c.Gather)*msPerTick:R},{c.Gather*msPerTick:R},{c.Upload*msPerTick:R},{c.SetData*msPerTick:R},{c.SetDataCalls},{c.Complete*msPerTick:R},{c.Cull*msPerTick:R},{c.CullCalls}"));
                        }
                        double ms = ns[f] > 0 && blocks[f] == 1 ? ns[f] / 1e6 : -1;
                        audit.WriteLine($"{mode},{s.brg},{targets.Length},{motion},{round},{f},{s.cameraId},{issued[f]},{ages[f]},{blocks[f]},{ns[f]}");
                        visibility.WriteLine($"{mode},{targets.Length},{motion},{round},{f},{s.cameraId},{s.generation},{s.sequence},{(s.brg?s.visible.ToString():"NA")},{(s.brg?s.visibleInstances.ToString():"NA")},{colored}");
                        output.WriteLine($"{mode},{s.brg},{targets.Length},{motion},{round},{f},{s.cpuMs:R},{ms:R},{blocks[f]},{s.gcBytes},{s.rendererScans},{s.relativeUploads},{s.relativeBytes},{s.h2Bytes},{s.residentUpdates},{s.fullUploads},{s.poseResolutions},{s.visible},{s.commands},{s.owned},{s.residents},{s.generation},{s.sequence},{s.cameraId}");
                    }
                    output.Flush();
                    visibility.Flush();
                    costs?.Flush();
                    stages?.Flush();
                    audit.Flush();
                    flushedTimingBatches++;
                }
            }
            finally
            {
                foreach (var recorder in recorders)
                    if (recorder != null) recorder.enabled = false;
            }
        }

        // A separate diagnostic run. Read back each object removal and restoration;
        // never count these draws as performance samples.
        void AuditCubeVisibility(MeshRenderer[] targets)
        {
            Debug.Log($"Cube audit {mode} begin");
            var baseline = new Color32[W * H];
            int Capture(bool initial, MeshRenderer hidden = null)
            {
                probe.Render(camera, hidden ? targets.Where(r => r != hidden).ToArray() : targets);
                if (hidden) Check(hidden.forceRenderingOff, "Hidden Cube was restored during capture");
                var read = AsyncGPUReadback.Request(target, 0);
                read.WaitForCompletion();
                Check(!read.hasError, "Cube audit readback failed");
                var pixels = read.GetData<Color32>();
                if (initial) pixels.CopyTo(baseline);
                int diff = 0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    var a = pixels[i];
                    var b = baseline[i];
                    if (a.r != b.r || a.g != b.g || a.b != b.b) diff++;
                }
                return diff;
            }
            Capture(true);
            using var writer = new StreamWriter(Path.Combine(root, mode + "-cubes.csv"));
            writer.WriteLine("parent,name,x,y,z,localX,proxy,placeholder,forcedOff,changedPixels,restoreDiff");
            foreach (var cube in targets.Where(r => r.name.StartsWith("Cube_", StringComparison.Ordinal)))
            {
                var t = cube.transform;
                var p = t.position;
                var owner = cube.GetComponent<Omni.Logical.Transform>();
                var off = cube.forceRenderingOff;
                int changed;
                try
                {
                    cube.forceRenderingOff = true;
                    changed = Capture(false, cube);
                }
                finally { cube.forceRenderingOff = off; }
                int restored = Capture(false);
                writer.WriteLine(FormattableString.Invariant($"{t.parent.name},{cube.name},{p.x:R},{p.y:R},{p.z:R},{t.localPosition.x:R},{owner?.IsPoseNeutralizedForFiniteProxy},{owner?.IsUnityTransformPlaceholder},{off},{changed},{restored}"));
            }
            Debug.Log($"Cube audit {mode} end");
        }

        Vector3 origin, dimensions;
        double distance = 50000;

        static Scalar LogicalValue(double value) =>
            Scalar.TryFromDouble(value, out var result) ? result : throw new ArithmeticException();

        void AtDistance(double meters)
        {
            double scale = meters / 50000;
            distance = radial ? meters : (double)(float)meters;
            foreach (var plate in new[] { red, blue })
            {
                if (radial)
                {
                    var logical = plate.GetComponent<Omni.Logical.Transform>();
                    logical.LocalPosition = new Omni.Logical.Vector3(LogicalValue(distance),
                        LogicalValue(origin.y * scale), LogicalValue(origin.z * scale));
                    logical.LocalScale = new Omni.Logical.Vector3(LogicalValue(dimensions.x * scale),
                        LogicalValue(dimensions.y * scale), LogicalValue(dimensions.z * scale));
                    logical.SyncUnityTransform();
                }
                else
                {
                    plate.transform.localPosition = new Vector3((float)distance, (float)(origin.y * scale), (float)(origin.z * scale));
                    plate.transform.localScale = dimensions * (float)scale;
                }
            }
        }

        IEnumerator Motion(double authored)
        {
            // Keep the D10 -widePhase sequence identical for the authored and diagnostic gaps.
            string[] args = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(args, "-productMotionGaps");
            bool rotate = args.Contains("-productRotate");
            double requested = authored;
            if (flag >= 0)
            {
                string[] order = six ? new[] { "standard16", "standard24", "standard", "d16", "d24", "d32" } : OriginalModes;
                Check(flag + order.Length < args.Length && Array.LastIndexOf(args, "-productMotionGaps") == flag,
                    "Expected -productMotionGaps followed by gaps in metres for " + string.Join(", ", order));
                int slot = Array.IndexOf(order, mode) + 1;
                requested = double.Parse(args[flag+slot], NumberStyles.Float, CultureInfo.InvariantCulture);
                Check(double.IsFinite(requested) && requested > 0 && requested < distance, "Invalid motion gap");
                File.AppendAllText(root + "/motion-gaps.csv", FormattableString.Invariant($"{mode},{requested:R}\n"));
            }
            const int positions = 128, holds = 16;
            const float motionStep = .021173f;
            var reference = residentReplay && radial ? new Hash128[2,positions] : null;
            var logical = camera.GetComponent<Omni.Logical.Transform>();
            var rotation = camera.transform.rotation;
            double actual = Place(requested);
            Check(actual > 0, "Unrepresentable motion gap");
            Frame(true, true);
            yield return null;

            int clearSamples = 0;
            bool append = File.Exists(root + "/motion.csv");
            using var csv = new StreamWriter(root + "/motion.csv", append) { AutoFlush = true };
            using var summary = new StreamWriter(root + "/motion-summary.csv", append) { AutoFlush = true };
            using var spatial = new StreamWriter(root + "/" + mode + "-motion-spatial.csv");
            if (!append)
            {
                csv.WriteLine(DepthRecordColumns.MotionSamples);
                summary.WriteLine(DepthRecordColumns.MotionSummary);
            }
            spatial.WriteLine("phase,x,y,overlap,common,fbWrong,bfWrong,fbRedToBlue,fbBlueToRed,bfRedToBlue,bfBlueToRed,fbLongestWrong,bfLongestWrong");
            string Ratio(long n, long d) => d == 0 ? "" : ((double)n/d).ToString("R", CultureInfo.InvariantCulture);
            // Bit 0 marks overlap, bits 1 and 2 mark blue in the respective orders.
            var previous = new byte[W*H];
            var lastInput = Vector4.zero;
            foreach (bool stopped in new[] { false, true })
            {
                string phase = rotate ? (stopped ? "rotateStop" : "rotate") : (stopped ? "stop" : "move");
                string key = FormattableString.Invariant($"{mode},{brg && radial},{phase},{distance:R},{requested:R},{actual:R}");
                var inputs = new System.Collections.Generic.HashSet<Vector4>();
                var errors = new double[stopped ? holds : positions];
                var areas = new int[errors.Length];
                // One byte per counter is sufficient for at most 128 observations per phase.
                var visits = new byte[W*H];
                var shared = new byte[W*H];
                var wrong = new byte[2*W*H];
                var streak = new byte[2*W*H];
                var longest = new byte[2*W*H];
                var changes = new byte[4*W*H];
                var flips = new long[4];
                var maxRun = new int[2];
                long overlap = 0, ordered = 0, reversed = 0, dependent = 0, mistakes = 0, common = 0;
                int changedSteps = 0, lastChange = -1, coverageChanges = 0;
                for (int sample = 0; sample < errors.Length; sample++)
                {
                    float x = rotate ? 0 : (stopped ? positions - 1 : sample) * motionStep;
                    if (!stopped)
                    {
                        var q = rotate ? Quaternion.AngleAxis(sample * .0008f, Vector3.up) * rotation : rotation;
                        if (radial)
                        {
                            if (!Scalar.TryFromDouble(x, out var sx)) throw new ArithmeticException();
                            if (!rotate || sample == 0)
                                logical.LocalPosition = new Omni.Logical.Vector3(sx, Scalar.Zero, Scalar.Zero);
                            if (rotate)
                            {
                                if (!Omni.Logical.Quaternion.TryFromFloat4(q.x,q.y,q.z,q.w,out var orientation))
                                    throw new ArithmeticException();
                                logical.LocalRotation = orientation;
                            }
                            logical.SyncUnityTransform();
                        }
                        else camera.transform.SetPositionAndRotation(new Vector3(x,0,0), q);
                    }
                    yield return null;
                    var p = Observe(actual, requested, -1, root);
                    if (reference != null && !stopped)
                    {
                        reference[0,sample] = Hash128.Compute(p.fb);
                        reference[1,sample] = Hash128.Compute(p.bf);
                    }
                    if (sawClearCode) clearSamples++;
                    Check(p.overlap >= 100, $"Missing motion overlap {mode} {phase} {sample}");
                    Vector4 input;
                    if (radial)
                    {
                        Check(RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(), out var packet)
                            && packet.HasLogicalCenter, "Missing motion camera packet");
                        input = rotate ? packet.ViewRow2 : packet.OriginRelative;
                    }
                    else input = rotate ? camera.worldToCameraMatrix.GetRow(2) : camera.worldToCameraMatrix.GetColumn(3);
                    bool unique = inputs.Add(input);
                    Check(stopped ? input.Equals(lastInput) : unique, $"Unexpected motion input {mode} {phase} {sample}: {input}");
                    lastInput = input;

                    int both = 0, entered = 0, left = 0, orderDiff = 0;
                    var delta = new int[4];
                    for (int i = 0; i < previous.Length; i++)
                    {
                        int old = previous[i];
                        var c = p.map[i];
                        if ((c.r | c.g | c.b) == 0)
                        {
                            if (old != 0)
                            {
                                left++;
                                previous[i] = streak[2*i] = streak[2*i+1] = 0;
                            }
                            continue;
                        }
                        visits[i]++;
                        int now = 1 | (IsBlue(p.fb[i]) ? 2 : 0) | (IsBlue(p.bf[i]) ? 4 : 0);
                        if (now == 3 || now == 5) orderDiff++;
                        if (old != 0) { both++; shared[i]++; }
                        else if (sample != 0 || stopped) entered++;
                        for (int order = 0; order < 2; order++)
                        {
                            int j = 2*i + order, bit = 2 << order;
                            bool blueNow = (now & bit) != 0;
                            if (blueNow)
                            {
                                wrong[j]++;
                                streak[j]++;
                                if (streak[j] > longest[j]) longest[j] = streak[j];
                                if (streak[j] > maxRun[order]) maxRun[order] = streak[j];
                            }
                            else streak[j] = 0;
                            if (old == 0 || ((old ^ now) & bit) == 0) continue;
                            int direction = order*2 + (blueNow ? 0 : 1);
                            delta[direction]++;
                            changes[4*i + direction]++;
                        }
                        previous[i] = (byte)now;
                    }
                    // Stop step 0 compares against the last moving sample at the same pose.
                    Check((!stopped && sample == 0) || (both > 0 && both + entered == p.overlap),
                        $"No common motion pixels {mode} {phase} {sample}");
                    if (delta.Sum() != 0) { changedSteps++; lastChange = sample; }
                    if (entered + left != 0) coverageChanges++;
                    errors[sample] = p.error;
                    areas[sample] = p.overlap;
                    overlap += p.overlap;
                    ordered += p.ordered;
                    reversed += p.reversed;
                    mistakes += p.wrong + p.wrongReverse;
                    dependent += orderDiff;
                    common += both;
                    for (int j = 0; j < 4; j++) flips[j] += delta[j];
                    int ties = p.overlap - p.ordered - p.reversed;
                    csv.WriteLine(FormattableString.Invariant($"{key},{sample},{x:R},{input.x:R},{input.y:R},{input.z:R},{input.w:R},{jsonFrame},{p.overlap},{p.ordered},{ties},{p.reversed},{p.wrong},{p.wrongReverse},{p.error:R},{p.rate:R},{Ratio(ties,p.overlap)},{Ratio(p.reversed,p.overlap)},{orderDiff},{Ratio(orderDiff,p.overlap)},{both},{entered},{left},{delta[0]},{delta[1]},{delta[2]},{delta[3]},{Ratio(delta[0]+delta[1],both)},{Ratio(delta[2]+delta[3],both)},{Ratio(delta[0]+delta[2],2*both)},{Ratio(delta[1]+delta[3],2*both)},{Ratio(delta.Sum(),2*both)},{maxRun[0]},{maxRun[1]}"));
                }
                var stats = DepthPhaseSummary.Calculate(errors, areas);
                summary.WriteLine(FormattableString.Invariant($"{key},{errors.Length},{inputs.Count},{stats.Mean:R},{Ratio(mistakes,2*overlap)},{stats.Median:R},{stats.Best:R},{stats.Worst:R},{stats.P90:R},{stats.P95:R},{stats.P99:R},{stats.Variance:R},{overlap},{Ratio(ordered,overlap)},{Ratio(overlap-ordered-reversed,overlap)},{Ratio(reversed,overlap)},{Ratio(dependent,overlap)},{common},{Ratio(flips[0]+flips[1],common)},{Ratio(flips[2]+flips[3],common)},{Ratio(flips[0]+flips[2],2*common)},{Ratio(flips[1]+flips[3],2*common)},{Ratio(flips.Sum(),2*common)},{maxRun[0]},{maxRun[1]},{changedSteps},{lastChange},{coverageChanges}"));
                for (int i = 0; i < visits.Length; i++)
                    if (visits[i] != 0)
                        spatial.WriteLine($"{phase},{i%W},{i/W},{visits[i]},{shared[i]},{wrong[2*i]},{wrong[2*i+1]},{changes[4*i]},{changes[4*i+1]},{changes[4*i+2]},{changes[4*i+3]},{longest[2*i]},{longest[2*i+1]}");
            }
            // Replay each order without refreshing materials or visibility between positions.
            // The reference frames above independently verify overlap, colours and ordering.
            if (reference != null)
            {
                using var replay = new StreamWriter(root + "/" + mode + "-resident.csv");
                replay.WriteLine("order,sample,xM,owned,visible,commands,relativeBytes,generation,sequence,reference,observed");
                for (int order = 0; order < 2; order++)
                {
                    red.sharedMaterial.renderQueue = order == 0 ? 2000 : 2010;
                    blue.sharedMaterial.renderQueue = order == 0 ? 2010 : 2000;
                    probe.PrepareMaterials(red.sharedMaterial, blue.sharedMaterial);
                    int reused = 0;
                    for (int sample = 0; sample < positions; sample++)
                    {
                        float x = sample * motionStep;
                        logical.LocalPosition = new Omni.Logical.Vector3(LogicalValue(x), Scalar.Zero, Scalar.Zero);
                        logical.SyncUnityTransform();
                        yield return null;
                        var receipt = probe.Render(camera, red, blue);
                        var read = AsyncGPUReadback.Request(target,0);
                        read.WaitForCompletion();
                        Check(!read.hasError, "Resident replay readback failed");
                        var observed = Hash128.Compute(read.GetData<Color32>());
                        replay.WriteLine(FormattableString.Invariant($"{order},{sample},{x:R},{receipt.owned},{receipt.visible},{receipt.commands},{receipt.relativeBytes},{receipt.generation},{receipt.sequence},{reference[order,sample]},{observed}"));
                        Check(reference[order,sample] == observed, $"Resident colour mismatch {mode}/{order}/{sample}");
                        if (sample > 0 && receipt.relativeBytes == 96) reused++;
                    }
                    Check(reused > 0, $"No exponent reuse in {mode}/{order}");
                }
            }
            if (six && mode == "standard16")
            {
                Check(clearSamples == positions + holds, "Unexpected standard D16 clear-code coverage");
                File.WriteAllText(root + "/motion-limit.csv", $"mode,state,samples\n{mode},ClearCodeLimit,{clearSamples}\n");
            }
        }

        IEnumerator Grid()
        {
            double[] distances = Environment.GetCommandLineArgs().Contains("-productQuick")
                ? new[] { 1d, 50000d, 1e6 }
                : new[] { camera.nearClipPlane * 1.25, 1, 10, 100, 1000, 10000, 50000, 100000,
                    1e6, 6371000, 384400000, 149597870700, 9.4607304725808e15, Math.Pow(2,95) * .8 };
            if (Environment.GetCommandLineArgs().Contains("-productFar"))
            {
                distances = distances.Where(d => d >= 1e11).ToArray();
                // All standard samples will be clipped. Verify their actual attachments at
                // the authored distance without recording a measurement at the clipped points.
                if (six && !radial)
                {
                    Frame(true,true);
                    yield return null;
                }
            }
            foreach (double d in distances)
            {
                var folder = root + "/grid/" + d.ToString("R",CultureInfo.InvariantCulture);
                Directory.CreateDirectory(folder + "/matched");
                bool append = File.Exists(folder + "/scan.csv");
                if (!append) File.WriteAllText(folder + "/device.txt", File.ReadAllText(root + "/device.txt"));
                else File.AppendAllText(folder + "/device.txt", File.ReadAllLines(root + "/device.txt").Last() + "\n");
                using var csv = new StreamWriter(folder + "/scan.csv", append) { AutoFlush = true };
                if (!append) csv.WriteLine(ScanHeader);
                if (!radial && d >= camera.farClipPlane)
                {
                    File.WriteAllText(folder + "/" + mode + ".txt","FarClip");
                    continue;
                }
                if (radial && Environment.GetCommandLineArgs().Contains("-productScaled"))
                {
                    var radialCamera = camera.GetComponent<RadialCamera>();
                    float scale = (float)Math.Min(1,50000/d);
                    radialCamera.SetViewScale(scale);
                    Check(Math.Abs(radialCamera.EffectiveLog2ViewScale - Math.Log(scale,2)) < 1e-4,
                        $"Unexpected view scale for {mode} at {d:R}");
                    File.AppendAllText(folder + "/device.txt", FormattableString.Invariant(
                        $"{mode} requestedScale={scale:R} effectiveLog2Scale={radialCamera.EffectiveLog2ViewScale:R}\n"));
                }
                if (d >= 1e11 && Environment.GetCommandLineArgs().Contains("-productUnlit"))
                {
                    var shader = UseUnlitPlates();
                    File.AppendAllText(folder + "/device.txt",$"{mode} shader={shader.name}\n");
                }
                bool emission = d >= 1e11 && Environment.GetCommandLineArgs().Contains("-productEmission");
                if (emission)
                {
                    // Preserve the product Lit pass and mesh. Isolate visibility from large-distance lighting.
                    foreach (var plate in new[] { red,blue })
                    {
                        var mat = plate.sharedMaterial;
                        Check(mat.HasProperty("_EmissionColor"),"Missing Lit emission");
                        mat.SetColor("_EmissionColor",plate == red ? Color.red : Color.blue);
                        mat.EnableKeyword("_EMISSION");
                    }
                    File.AppendAllText(folder + "/device.txt",$"{mode} emissionID=True\n");
                }
                AtDistance(d);
                var run = Search(d / 50000 * .05078125,DepthErrorMetric.Primary,folder,csv);
                while (run.MoveNext()) yield return null;
            }
        }

        bool sawClearCode;
        bool earlyClearCode;

        IEnumerator Reach()
        {
            Frame(true,true);
            yield return null;
            string path = root + "/distance.csv";
            bool append = File.Exists(path);
            using var csv = new StreamWriter(path, append) { AutoFlush = true };
            if (!append)
                csv.WriteLine(DepthRecordColumns.Distance);
            double[] gaps = Environment.GetCommandLineArgs().Contains("-productQuick")
                ? new[] { .05 } : new[] { 1e-6,1e-5,1e-4,.001,.01,.05,.1,1,10,100 };
            foreach (double gap in gaps)
            {
                double pass = double.NaN, fail = double.NaN;
                // For coarse perspective formats a large gap can already be unresolvable
                // at 32 times its size. Start close enough to obtain a passing sample.
                double near = camera.nearClipPlane;
                if (six && radial)
                {
                    Check(RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(), out var current),
                        "Missing reach camera packet");
                    near = current.LogicalNearClip;
                }
                double startRatio = 32;
                if (six && !radial)
                {
                    // Both plates are off axis. At distance d, the projected overlap as a
                    // fraction of the rear width is 1 - (abs(offset)/width - .5)*gap/d.
                    // Keep at least a quarter on each axis (the authored plate spans 65 px).
                    double offsetWidths = Math.Max(Math.Abs(origin.y / dimensions.y), Math.Abs(origin.z / dimensions.z));
                    startRatio = Math.Max(2, (offsetWidths - .5) / .75);
                }
                double d = Math.Max(near * 1.25, gap * startRatio);
                double oneStep = double.NaN;
                if (six && radial) oneStep = gap / (Math.Pow(2, depth.range.y) - 1);
                else if (six && mode != "standard")
                {
                    // The projected separation of the two planes is A * gap / (d * (d+gap)).
                    double a = near / (1 - near / camera.farClipPlane);
                    double k = mode == "standard16" ? 65535 : 16777215;
                    oneStep = (Math.Sqrt(gap * gap + 4 * a * gap * k) - gap) / 2;
                }
                var results = new System.Collections.Generic.SortedDictionary<double, double>();
                double cap = radial ? 1e27 : camera.farClipPlane * .95 - gap;
                string status = "IterationLimit";
                (double actual,int overlap,int wrong,int wrongReverse,int ordered,int reversed,double error) last = default;
                void Record(string state)
                {
                    csv.WriteLine($"{mode},{brg && radial},{gap:R},{last.actual:R},{distance:R},{last.overlap},{last.wrong},{last.wrongReverse},{last.ordered},{last.overlap-last.ordered-last.reversed},{last.reversed},{last.error:R},{pass:R},{fail:R},{state}");
                }
                bool Sample(double at)
                {
                    AtDistance(at);
                    double actual = Place(gap);
                    var p = Observe(actual, gap, -1, root);
                    last = (actual,p.overlap,p.wrong,p.wrongReverse,p.ordered,p.reversed,p.error);
                    if (p.overlap < 100) { status = "InsufficientCoverage"; return false; }
                    if (actual <= 0) { status = "FloatInputLimit"; return false; }
                    if (sawClearCode) { status = "ClearCodeLimit"; return false; }
                    results[distance] = p.error;
                    pass = fail = double.NaN;
                    foreach (var pair in results)
                    {
                        if (pair.Value > DepthErrorMetric.Primary) { fail = pair.Key; break; }
                        pass = pair.Key;
                    }
                    return true;
                }
                for (int step = 0; step < 80; step++)
                {
                    if (!Sample(d)) break;
                    if (!double.IsNaN(fail))
                    {
                        if (double.IsNaN(pass)) { status = "NoMeasuredPass"; break; }
                        Record("Searching");
                        double start = pass, end = Math.Min(cap, fail * 1.25);
                        // Changing distance changes quantization phase. Retain all secondary crossings.
                        for (int i = 1; i <= 16; i++)
                        {
                            if (!Sample(start * Math.Pow(end/start,i/16d))) break;
                            Record("LocalScan");
                            yield return null;
                        }
                        if (status != "IterationLimit") break;
                        for (int i = 0; i < 16 && fail - pass > fail / 256; i++)
                        {
                            if (!Sample(Math.Sqrt(pass * fail))) break;
                            if (fail - pass > fail / 256) Record("Searching");
                            yield return null;
                        }
                        if (status == "IterationLimit" && fail - pass <= fail / 256)
                            status = results.Any(pair => pair.Key > fail && pair.Value <= DepthErrorMetric.Primary)
                                ? "NonMonotonic" : "LocalBracket";
                        break;
                    }
                    if (d >= cap) { status = radial ? "RangeLimit" : "FarClipMargin"; break; }
                    Record("Searching");
                    yield return null;
                    d = Math.Min(distance * 2, cap);
                    // Sample the transition more densely. The model never establishes an endpoint.
                    if (six && double.IsFinite(oneStep) && distance >= oneStep * .5 && distance < oneStep * 2)
                        d = Math.Min(d, distance * 1.125);
                    if (distance < 50000 && d > 50000) d = 50000;
                }
                Record(status);
            }
        }

        (Color32[] fb, Color32[] bf, Color32[] map, int overlap, int ordered, int reversed, int wrong, int wrongReverse, double rate, double error)
            Observe(double actual, double requested, int step, string root, bool needMap = true)
        {
            // Negative steps consume the result before the next observation. Bracket snapshots
            // must instead own their pixels until both bounds have been exported.
            bool reuse = step < 0;
            var f = Frame(true, false, slot: reuse ? 0 : -1);
            var b = Frame(false, true, slot: reuse ? 1 : -1);
            if (step == 0)
            {
                var props = new MaterialPropertyBlock();
                red.GetPropertyBlock(props);
                Debug.Log($"Product properties {mode} relative={props.GetVector("_RadialGlobal_RadialTransformRelative")} exponents={props.GetVector("_RadialGlobal_RadialTransformExponents")} basis={props.GetVector("_RadialGlobal_RadialTransformBasisRow0")} use={props.GetFloat("_RadialGlobal_UseRadialTransform")}");
                Debug.Log($"Product diagnostic {mode} depth={f.depth.Count(v=>v>0)} max={f.depth.Max()} range={depth.range} camera={camera.transform.position} rotation={camera.transform.rotation} viewport={camera.WorldToViewportPoint(red.transform.position)} bounds={red.bounds} layer={red.gameObject.layer} mask={camera.cullingMask} near={camera.nearClipPlane} far={camera.farClipPlane} shader={red.sharedMaterial.shader.name} visible={red.isVisible} mpb={red.HasPropertyBlock()}");
                Export(root + "/" + mode + "-front", f.pixels);
                Export(root + "/" + mode + "-back", b.pixels);
                Debug.Log($"Plate colors {mode} {f.pixels.OrderByDescending(c => c.r).First()} {b.pixels.OrderByDescending(c => c.b).First()}");
            }
            if (step >= 0 && (step < 4 || step % 4 == 0))
            {
                var block = new MaterialPropertyBlock();
                blue.GetPropertyBlock(block);
                Debug.Log($"Gap {mode} want={requested:R} actual={actual:R} x={blue.transform.localPosition.x:R} packet={block.GetVector("_RadialGlobal_RadialTransformRelative").x:R} minZ={b.depth.Max():R} front={f.depth.Max():R}");
            }
            var fb = Frame(true, true, slot: reuse ? 2 : -1).pixels;
            var bf = Frame(true, true, true, reuse ? 3 : -1).pixels;
            // Phase statistics consume the counts only. Motion still uses the per-pixel map.
            var map = !needMap ? null : reuse ? (scratchMap ??= new Color32[fb.Length]) : new Color32[fb.Length];
            if (map != null) Array.Fill(map, new Color32(0, 0, 0, 255));
            int overlap = 0, ordered = 0, reversed = 0, wrong = 0, wrongReverse = 0;
            sawClearCode = false;
            earlyClearCode = false;
            int direct = 0, flipped = 0;
            for (int i = 0; i < fb.Length; i++)
            {
                if (!IsRed(f.pixels[i]) || !IsBlue(b.pixels[i])) continue;
                int j = (H - 1 - i / W) * W + i % W;
                // A reversed D16 rear surface can already equal clear while the front is visible.
                // Either isolated surface still provides orientation evidence.
                if (f.depth[i] > 0 || b.depth[i] > 0) direct++;
                if (f.depth[j] > 0 || b.depth[j] > 0) flipped++;
            }
            for (int i = 0; i < fb.Length; i++)
            {
                if (!IsRed(f.pixels[i]) || !IsBlue(b.pixels[i])) continue;
                int j = direct >= flipped ? i : (H - 1 - i / W) * W + i % W;
                float a = f.depth[j], z = b.depth[j];
                if (six && mode == "standard16" && (a == 0 || z == 0))
                {
                    // A missing sample at ordinary depths must still fail. Allow clear only
                    // near the last half interval of the actual reversed perspective mapping.
                    double near = camera.nearClipPlane, far = camera.farClipPlane;
                    double clearAt = near / (.5 / 65535 * (1 - near / far) + near / far);
                    if (!sawClearCode)
                    {
                        var projection = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true);
                        Debug.Log($"D16 clear d={distance:R} gap={actual:R} clearAt={clearAt:R} front={a:R} rear={z:R} direct={direct} flipped={flipped} frontMax={f.depth.Max():R} rearMax={b.depth.Max():R} m22={projection.m22:R} m23={projection.m23:R}");
                    }
                    // Keep an early clear in the final interval as an anomalous grid result.
                    // Never report it as a successful separation or accept missing near depths.
                    double oneCodeAt = near / (1d / 65535 * (1 - near / far) + near / far);
                    bool early = (a == 0 && distance < clearAt * .99999) ||
                        (z == 0 && distance + actual < clearAt * .99999);
                    Check(a >= 0 && a <= 1 && z >= 0 && z <= 1 &&
                        (!early || (step > 0 && a > 0 && z == 0 && distance + actual >= oneCodeAt &&
                            Environment.GetCommandLineArgs().Contains("-productGrid"))), "Unexpected D16 clear depth");
                    earlyClearCode |= early;
                    sawClearCode = true;
                }
                else Check(a > 0 && a <= 1 && z > 0 && z <= 1, "Missing single-plate depth");
                Check((IsRed(fb[i]) || IsBlue(fb[i])) && (IsRed(bf[i]) || IsBlue(bf[i])), "Missing composite color");
                if (overlap == 0) frontDepthBits = BitConverter.SingleToInt32Bits(a);
                if (depthPairs != null && mode == "d32" && !needMap)
                {
                    var pair = (BitConverter.SingleToInt32Bits(a), BitConverter.SingleToInt32Bits(z));
                    depthPairs.TryGetValue(pair, out int count);
                    depthPairs[pair] = count + 1;
                }
                overlap++;
                if (map != null)
                    map[i] = a > z ? new Color32(0,255,0,255) : a < z ? new Color32(255,0,0,255) : new Color32(255,255,0,255);
                if (a > z) ordered++;
                if (a < z) reversed++;
                if (IsBlue(fb[i])) wrong++;
                if (IsBlue(bf[i])) wrongReverse++;
            }
            double rate = overlap == 0 ? double.NaN : (double)ordered / overlap;
            if (step == 0 && overlap > 0)
                Check(ordered + reversed == 0 && wrong == overlap && wrongReverse == 0,
                    $"Coplanar control {mode} overlap={overlap}, order={ordered}, reverse={reversed}, wrong={wrong}/{wrongReverse}");
            double error = overlap == 0 ? double.NaN : DepthErrorMetric.Average(overlap, wrong, wrongReverse);
            return (fb,bf,map,overlap,ordered,reversed,wrong,wrongReverse,rate,error);
        }

        double Place(double gap)
        {
            if (!radial)
            {
                var p = blue.transform.localPosition;
                p.x = (float)(distance + gap);
                blue.transform.localPosition = p;
                return (double)blue.transform.localPosition.x - distance;
            }
            var logical = blue.GetComponent<Omni.Logical.Transform>();
            var near = red.GetComponent<Omni.Logical.Transform>().LocalPosition.X;
            var local = logical.LocalPosition;
            if (!Scalar.TryFromDouble(gap, out var wanted) || !Scalar.TryAdd(near, wanted, out var far))
                throw new ArithmeticException();
            logical.LocalPosition = new Omni.Logical.Vector3(far, local.Y, local.Z);
            logical.SyncUnityTransform();
            if (!Scalar.TrySubtract(logical.LocalPosition.X, near, out var actual) || !actual.TryToDouble(out var meters))
                throw new ArithmeticException();
            return meters;
        }

        readonly Color32[][] scratchColors = new Color32[4][];
        readonly float[][] scratchDepths = new float[2][];
        Color32[] scratchMap;

        (Color32[] pixels, float[] depth) Frame(bool front, bool back, bool reverse = false, int slot = -1)
        {
            var nearPose = radial ? red.GetComponent<Omni.Logical.Transform>() : null;
            var farPose = radial ? blue.GetComponent<Omni.Logical.Transform>() : null;
            var beforeNear = radial ? nearPose.LocalPosition : default;
            var beforeFar = radial ? farPose.LocalPosition : default;
            if (layers)
            {
                // Keep Logical poses resident even when a Unity proxy cannot represent a plate.
                red.gameObject.layer = 0;
                blue.gameObject.layer = 1;
                camera.cullingMask = (front ? 1 : 0) | (back ? 2 : 0);
            }
            else
            {
                red.gameObject.SetActive(front);
                blue.gameObject.SetActive(back);
            }
            red.sharedMaterial.renderQueue = reverse ? 2010 : 2000;
            blue.sharedMaterial.renderQueue = reverse ? 2000 : 2010;
            if (radial && brg) probe.PrepareMaterials(red.sharedMaterial, blue.sharedMaterial);
            int before = depth.count;
            var receipt = probe.Render(camera, front && back ? new[] { red, blue } : new[] { front ? red : blue });
            if (radial)
                Check(nearPose.LocalPosition.Equals(beforeNear) && farPose.LocalPosition.Equals(beforeFar),
                    $"Logical plate position changed during {mode} render: front={front}, back={back}, layers={layers}");
            jsonFrame++;
            receipts.WriteLine($"{{\"frame\":{jsonFrame},\"variant\":{variant},\"mode\":\"{mode}\",\"front\":{(front?1:0)},\"back\":{(back?1:0)},\"reverse\":{(reverse?1:0)},\"sample\":{JsonUtility.ToJson(receipt)}}}");
            bool firstSample = six && !recordedFormat;
            RecordFormat(depth.count != before + 1 ? "MissingDepthPass" : depth.actual != format ?
                "AttachmentSubstitution" : !ExpectedRange(depth.range) ? "UnexpectedEncoding" : "Matched");
            if (firstSample && depth.count == before + 1 && depth.actual != format)
                throw new AttachmentSubstitutionException();
            Check(depth.count == before + 1 && depth.actual == format, $"Expected {format}, got {depth.actual}, copies={depth.count-before}");
            Check(ExpectedRange(depth.range),
                $"Unexpected {mode} encoding {depth.range}");
            var color = AsyncGPUReadback.Request(target, 0);
            color.WaitForCompletion();
            Check(!color.hasError, "Color readback failed");
            var rawColors = color.GetData<Color32>();
            var pixels = slot < 0 ? rawColors.ToArray() : (scratchColors[slot] ??= new Color32[rawColors.Length]);
            if (slot >= 0) rawColors.CopyTo(pixels);
            if (front && back) return (pixels, null);
            var read = AsyncGPUReadback.Request(depth.output.rt, 0);
            read.WaitForCompletion();
            Check(!read.hasError, "Depth readback failed");
            var rawDepth = read.GetData<float>();
            if (slot < 0) return (pixels, rawDepth.ToArray());
            var depths = scratchDepths[slot] ??= new float[rawDepth.Length];
            rawDepth.CopyTo(depths);
            return (pixels, depths);
        }
        int jsonFrame;
        static bool IsRed(Color32 c) => c.r > c.b + 10;
        static bool IsBlue(Color32 c) => c.b > c.r + 10;

        IEnumerator ThicknessStudy(double authored)
        {
            using var report = new StreamWriter(root + "/thickness.csv") { AutoFlush = true };
            report.WriteLine("mode,brg,distanceM,thicknessM,objectEye,predictedObjectRoundingM,predictedWorldRoundingM,folder");
            double HalfStepBoundary(double position)
            {
                float high = (float)position;
                double next = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(high) + 1);
                return (next - high) * .5 + (high - position);
            }
            foreach (float thickness in new[] { .02f, .015625f, .0175f, .03f })
            {
                // Both plate centres and their Y/Z extent stay fixed. Only the common X scale varies.
                foreach (var plate in new[] { red, blue })
                {
                    var logical = plate.GetComponent<Omni.Logical.Transform>();
                    var scale = logical.LocalScale;
                    logical.LocalScale = new Omni.Logical.Vector3(LogicalValue(thickness), scale.Y, scale.Z);
                    logical.SyncUnityTransform();
                }
                double eye = distance / thickness;
                string id = thickness.ToString("R",CultureInfo.InvariantCulture);
                string folder = root + "/" + id;
                Directory.CreateDirectory(folder + "/matched");
                File.Copy(root + "/device.txt",folder + "/device.txt");
                using var scan = new StreamWriter(folder + "/scan.csv") { AutoFlush = true };
                scan.WriteLine(ScanHeader);
                var run = Search(authored, DepthErrorMetric.Primary, folder, scan);
                while (run.MoveNext()) yield return null;
                report.WriteLine($"{mode},{brg},{distance:R},{(double)thickness:R},{eye:R},{HalfStepBoundary(eye)*thickness:R},{HalfStepBoundary(distance):R},{id}");
            }
        }

        IEnumerator ControlScan(double authored)
        {
            bool reposition = (variant & 2) != 0;
            string folder = $"{root}/v{variant}";
            Directory.CreateDirectory(folder + "/matched");
            if (reposition) AtDistance(50000);
            File.WriteAllText(folder + "/device.txt", File.ReadAllText(root + "/device.txt") +
                $"reposition={reposition} layers={layers}\n");
            using var scan = new StreamWriter(folder + "/scan.csv", mode != "d24") { AutoFlush = true };
            if (mode == "d24") scan.WriteLine(ScanHeader);
            var run = Search(authored, DepthErrorMetric.Primary, folder, scan);
            while (run.MoveNext()) yield return null;
        }

        IEnumerator SearchThresholds(double authored)
        {
            foreach (double threshold in new[] { DepthErrorMetric.Primary, DepthErrorMetric.Practical, DepthErrorMetric.HighQuality })
            {
                string id = DepthErrorMetric.Name(threshold);
                string folder = threshold == DepthErrorMetric.Primary ? root : root + "/" + id;
                Directory.CreateDirectory(folder + "/matched");
                if (folder != root)
                    File.WriteAllText(folder + "/device.txt", File.ReadAllText(root + "/device.txt").Replace("metric=E25-", "metric=" + id + "-"));
                string path = folder + "/scan.csv";
                bool append = File.Exists(path);
                using var csv = new StreamWriter(path, append) { AutoFlush = true };
                if (!append) csv.WriteLine(ScanHeader);
                var search = Search(authored, threshold, folder, csv);
                while (search.MoveNext()) yield return null;
            }
        }

        IEnumerator Search(double authored, double threshold, string root, StreamWriter scan)
        {
            // Prime the scene lighting and URP before measuring either isolated surface.
            Frame(true, true);
            yield return null;
            double lo = 0, hi = double.NaN, requested = 0;
            double lowError = 1, highError = 0;
            bool nonMonotonic = false;
            (Color32[] pixels, Color32[] reverse, Color32[] depthMap, double gap, double error) low = default, high = default;
            for (int step = 0; step < 32; step++)
            {
                double actual = Place(requested);
                Check(step == 0 || actual > lo && (double.IsNaN(hi) || actual < hi), "Unrepresentable gap");
                var (fb,bf,map,overlap,ordered,reversed,wrong,wrongReverse,rate,error) = Observe(actual,requested,step,root);
                if (overlap < 100 && Environment.GetCommandLineArgs().Contains("-productGrid"))
                {
                    File.WriteAllText(root + "/" + mode + "-coverage.txt", $"InsufficientCoverage d={distance:R} gap={actual:R} overlap={overlap} range={depth.range}");
                    yield break;
                }
                Check(overlap >= 100, $"Missing {mode} plates, overlap={overlap}");
                if (step == 0) File.AppendAllText(root + "/device.txt", $"{mode} distance={distance:R} log2Near={depth.range.x:R} log2Scale={(radial ? camera.GetComponent<RadialCamera>().EffectiveLog2ViewScale : 0):R} format={depth.actual}\n");
                if (sawClearCode && step > 0)
                {
                    if (step == 1)
                    {
                        Export(root + "/matched/" + mode, fb);
                        Save(root + "/" + mode + "-matched-label", (Color32[])fb.Clone(), actual, error);
                    }
                    string limit = earlyClearCode ? "EarlyClearMismatch" : "ClearCodeLimit";
                    scan.WriteLine($"{mode},False,{distance:R},{requested:R},{actual:R},{overlap},{ordered},{overlap-ordered-reversed},{reversed},{wrong},{wrongReverse},{rate:R},0,NaN,{limit}");
                    yield break;
                }
                if (error > lowError || error < highError) nonMonotonic = true;
                if (error <= threshold) { hi = actual; highError = error; high = (fb,bf,map,actual,error); }
                else { lo = actual; lowError = error; low = (fb,bf,map,actual,error); }
                float nearX = red.transform.localPosition.x;
                double quantum = (double)BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(nearX) + 1) - nearX;
                bool limited = !radial && hi - lo <= quantum;
                bool done = limited || lo > 0 && hi - lo <= hi / 256;
                string state = step == 0 ? "Control" : done ? (limited ? "FloatInputLimit" : "Bracketed") : "Searching";
                if (nonMonotonic) state += "NonMonotonic";
                scan.WriteLine($"{mode},{brg && radial},{distance:R},{requested:R},{actual:R},{overlap},{ordered},{overlap-ordered-reversed},{reversed},{wrong},{wrongReverse},{rate:R},{lo:R},{hi:R},{state}");
                if (step == 1)
                {
                    Export(root + "/matched/" + mode, fb);
                    Save(root + "/" + mode + "-matched-label", (Color32[])fb.Clone(), actual, error);
                }
                if (done)
                {
                    foreach (var side in new[] { "low", "high" })
                    {
                        var sample = side == "low" ? low : high;
                        string file = root + "/" + mode + "-" + side;
                        Export(file + "-reverse", sample.reverse);
                        Export(file + "-depth", sample.depthMap);
                        Export(file + "-front", sample.pixels);
                        Save(file, sample.pixels, sample.gap, sample.error);
                    }
                    yield break;
                }
                requested = step == 0 ? authored : double.IsNaN(hi) ? actual * 2 : (lo + hi) * .5;
                // Preserve the authored gap at step 1 for comparable captures.
                if (six && step == 1 && radial)
                {
                    double seed = distance * (Math.Pow(2, depth.range.y) - 1) * (1 - 2*threshold);
                    if (seed > lo && (double.IsNaN(hi) || seed < hi)) requested = seed;
                }
                // At 1 km a reversed D16 perspective interval can be wider than 10% of d.
                // Probe the next half-code transition before the off-axis plates stop overlapping.
                bool coarse = six && mode == "standard16" && Environment.GetCommandLineArgs().Contains("-productGrid");
                if (coarse && double.IsNaN(hi) && requested > distance * .1)
                {
                    double near = camera.nearClipPlane, far = camera.farClipPlane;
                    double code = 65535 * (near / distance - near / far) / (1 - near / far);
                    double edge = Math.Floor(code + .5) - .5;
                    double transition = near / (edge / 65535 * (1 - near / far) + near / far) - distance;
                    requested = Math.Max(actual + distance * .005, transition + distance * .001);
                }
                Check(requested <= distance * (coarse ? 1 : .1) && requested >= distance * 1e-15, "Search bounds exceeded");
                yield return null;
            }
            throw new InvalidOperationException("Search did not converge");
        }

        // Keep the label out of all measurements. Draw directly into the exported copy.
        void Save(string file, Color32[] pixels, double gap, double error)
        {
            const string alphabet = "0123456789ADEGPMRSTN.% +-";
            string[] rows = {
                "75557","26227","71747","71717","55711","74717","74757","71111","75757","75717",
                "25755","65556","74647","74557","75744","57755","65655","74717","72222","57775","00002","51245","00000","02720","00700"
            };
            string label = FormattableString.Invariant($"{mode.ToUpperInvariant()}   D {distance:G8} M   GAP {gap:G8} M   ERR {100d*error:0.00}%");
            Check(24 + label.Length * 17 <= W && label.All(c => alphabet.IndexOf(c) >= 0), $"Invalid label {label}");
            for (int y = H-56; y < H; y++)
                for (int x = 0; x < W; x++) pixels[y*W+x] = new Color32(13,25,44,255);
            for (int i = 0; i < label.Length; i++)
            {
                string glyph = rows[alphabet.IndexOf(label[i])];
                for (int y = 0; y < 20; y++)
                for (int x = 0; x < 12; x++)
                    if (((glyph[y/4]-'0') & (4 >> (x/4))) != 0)
                        pixels[(H-19-y)*W+24+i*17+x] = new Color32(233,244,255,255);
            }
            Export(file, pixels);
        }

        static void Export(string file, Color32[] pixels)
        {
            var image = new Texture2D(W,H,TextureFormat.RGBA32,false);
            try
            {
                image.SetPixels32(pixels);
                image.Apply();
                File.WriteAllBytes(file+".png",image.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(image); }
        }
    }
}
