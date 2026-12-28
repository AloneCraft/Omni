using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Reflection;
using UnityEngine.Rendering;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.VFX;

public static class SampleCameraCapture
{
    public static void Submit(Camera camera, RenderPipeline.StandardRequest request)
    {
        var adjustedOverlays = new List<Camera>();
        try
        {
            if (request.destination is RenderTexture target &&
                camera.TryGetComponent<UniversalAdditionalCameraData>(out var data) &&
                data.renderType == CameraRenderType.Base && data.cameraStack != null)
            {
                // StandardRequest assigns the offscreen target only to the base camera.
                // Screen overlays normally share the base display dimensions. Give them the same
                // capture dimensions so the depth-tested overlay uses the matching projection.
                foreach (Camera overlay in data.cameraStack)
                {
                    if (!overlay || !overlay.isActiveAndEnabled || overlay.targetTexture != null)
                        continue;
                    adjustedOverlays.Add(overlay);
                    overlay.targetTexture = target;
                }
            }
            RenderPipeline.SubmitRenderRequest(camera, request);
        }
        finally
        {
            foreach (Camera overlay in adjustedOverlays)
            {
                if (overlay) overlay.targetTexture = null;
            }
        }
    }
}

/// <summary>今回のサンプル複製でのみ使用するWindows PlayerのScene巡回と画像証跡。</summary>
public sealed class SamplePlayerAcceptance : MonoBehaviour
{
    [Serializable]
    sealed class BrgObservation
    {
        public string camera, view;
        public bool active, packet;
        public int frame, generation, owned, sequence, visible, commands;

        public static BrgObservation Read(Camera camera)
        {
            const string ns = "Omni.BatchRendering.";
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var service = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
                .Select(a => a.GetType(ns + "RadialSceneBatchRendererService")).Single(t => t != null);
            var keyType = service.Assembly.GetType(ns + "RadialBatchViewKey", true);
            var key = keyType.GetMethod("FromCamera", flags).Invoke(null, new object[] { camera });
            object[] args = { key, 0, 0, 0 };
            bool packet = (bool)service.GetMethod("TryGetCameraCullingDiagnosticsForView", flags).Invoke(null, args);
            return new BrgObservation
            {
                camera = camera.name, view = keyType.GetProperty("Value").GetValue(key).ToString(),
                frame = Time.frameCount, active = (bool)service.GetProperty("IsActive", flags).GetValue(null),
                generation = (int)service.GetProperty("BackendGeneration", flags).GetValue(null),
                owned = (int)service.GetProperty("OwnedRendererCountForDiagnostics", flags).GetValue(null),
                packet = packet, sequence = (int)args[1], visible = (int)args[2], commands = (int)args[3]
            };
        }
    }

    [Serializable]
    sealed class BrgCapture
    {
        public BrgObservation before, after;
        public string expected;
    }

    [Serializable]
    sealed class BrgRenderer
    {
        public string entity, scene, path;
        public int slot;
        public uint generation;
        public bool forceRenderingOff, registered, residentEnabled;
    }

    // 撮影後に常時抑止の一覧を照会する。一時的なカメラ別の抑止は BRG 所有に数えない。
    static void WriteBrgRenderers(string path)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var assemblies = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies();
        var registry = assemblies.Select(a => a.GetType("Omni.RadialRendererSuppressionRegistry")).Single(t => t != null);
        var service = assemblies.Select(a => a.GetType("Omni.BatchRendering.RadialSceneBatchRendererService")).Single(t => t != null);
        var renderers = new List<Renderer>();
        registry.GetMethod("AppendPersistentlySuppressed", flags).Invoke(null, new object[] { renderers });
        var lookup = service.GetMethod("TryGetResidentHandleForEntityDiagnostics", flags);
        var check = service.GetMethod("TryGetResidentEnabledForDiagnostics", flags);
        var handleType = check.GetParameters()[0].ParameterType;
        var slot = handleType.GetProperty("Slot", BindingFlags.Instance | BindingFlags.NonPublic);
        var generation = handleType.GetProperty("Generation", BindingFlags.Instance | BindingFlags.NonPublic);
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        foreach (Renderer renderer in renderers)
        {
            ulong id = EntityId.ToULong(renderer.GetEntityId());
            object[] args = { id, null };
            bool found = (bool)lookup.Invoke(null, args);
            object[] state = { args[1], false };
            bool registered = found && (bool)check.Invoke(null, state);
            var hierarchy = new Stack<string>();
            for (Transform t = renderer.transform; t != null; t = t.parent)
                hierarchy.Push(t.name + "[" + t.GetSiblingIndex() + "]");
            writer.WriteLine(JsonUtility.ToJson(new BrgRenderer
            {
                entity = id.ToString(), scene = renderer.gameObject.scene.path, path = string.Join("/", hierarchy),
                forceRenderingOff = renderer.forceRenderingOff, registered = registered,
                slot = found ? (int)slot.GetValue(args[1]) : 0,
                generation = found ? (uint)generation.GetValue(args[1]) : 0,
                residentEnabled = registered && (bool)state[1]
            }));
        }
    }

    public const string FantasyLoaderScene = "Assets/ThirdParty/FantasyKingdom/Scenes/Loader.unity";
    public const string FantasyOriginalLoaderScene = "Assets/Scenes/Loader.unity";
    const string FantasyVfxTestScene = "Assets/ThirdParty/FantasyKingdom/Art/FX/VFX_Files/VFXTestScene.unity";
    const string FantasyOriginalVfxTestScene = "Assets/Art/FX/VFX_Files/VFXTestScene.unity";
    public const string VfxLearningScene = "Assets/Samples/Visual Effect Graph/17.6.0/VFXLearningTemplates/Scenes/URP_VFX_Learning_Templates.unity";
    public const string FantasyDemoScene = "Assets/ThirdParty/FantasyKingdom/Scenes/Demo.unity";
    public const string FantasyOriginalDemoScene = "Assets/Scenes/Demo.unity";
    const string TransparentFogScene = "Assets/URPFog/Scenes/TransparentScene.unity";

    public static string FantasyDemoForLoader(string path, bool originalFantasy)
    {
        if (path == FantasyLoaderScene) return FantasyDemoScene;
        if (originalFantasy && path == FantasyOriginalLoaderScene) return FantasyOriginalDemoScene;
        return null;
    }

    [Serializable] sealed class IsolationReceipt
    {
        public int pid;
        public long processStartFileTimeUtc;
        public uint threadId;
        public string jobName;
        public string threadDesktop;
        public string inputDesktop;
        public bool inExpectedJob;
    }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr OpenJobObject(uint access, bool inherit, string name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool inside);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll", SetLastError = true)] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetUserObjectInformationW(IntPtr handle, int index, StringBuilder value, uint length, out uint required);

    static string DesktopName(IntPtr handle)
    {
        if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        var value = new StringBuilder(512);
        if (!GetUserObjectInformationW(handle, 2, value, (uint)(value.Capacity * 2), out _))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return value.ToString();
    }
#endif

    static void AssertAcceptanceIsolation(string directory)
    {
        if (Environment.GetEnvironmentVariable("OMNI_ACCEPT_ISOLATION_REQUIRED") != "1") return;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        string directDesktop = Environment.GetEnvironmentVariable("OMNI_ACCEPT_DIRECT_DESKTOP");
        string name = string.IsNullOrEmpty(directDesktop)
            ? Environment.GetEnvironmentVariable("OMNI_ACCEPT_BGO_JOB")
            : Environment.GetEnvironmentVariable("OMNI_ACCEPT_DIRECT_JOB");
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Acceptance job identity is missing.");
        IntPtr job = OpenJobObject(4, false, name);
        if (job == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        bool inside;
        try { if (!IsProcessInJob(GetCurrentProcess(), job, out inside)) throw new Win32Exception(Marshal.GetLastWin32Error()); }
        finally { if (!CloseHandle(job)) throw new Win32Exception(Marshal.GetLastWin32Error()); }
        uint thread = GetCurrentThreadId();
        string desktop = DesktopName(GetThreadDesktop(thread));
        IntPtr input = OpenInputDesktop(0, false, 1);
        string inputName;
        try { inputName = DesktopName(input); }
        finally { if (input != IntPtr.Zero && !CloseDesktop(input)) throw new Win32Exception(Marshal.GetLastWin32Error()); }
        using var currentProcess = System.Diagnostics.Process.GetCurrentProcess();
        var receipt = new IsolationReceipt { pid = currentProcess.Id, processStartFileTimeUtc = currentProcess.StartTime.ToUniversalTime().ToFileTimeUtc(),
            threadId = thread, jobName = name, threadDesktop = desktop, inputDesktop = inputName, inExpectedJob = inside };
        File.WriteAllText(Path.Combine(directory, "player-isolation.json"), JsonUtility.ToJson(receipt, true));
        bool expectedDesktop = string.IsNullOrEmpty(directDesktop)
            ? desktop.StartsWith("BgoRender_", StringComparison.Ordinal)
            : string.Equals(desktop, directDesktop, StringComparison.Ordinal);
        if (!inside || !expectedDesktop || desktop == inputName)
            throw new InvalidOperationException("Player does not belong to the expected acceptance job and isolated desktop.");
#else
        throw new PlatformNotSupportedException("The acceptance isolation probe requires a Windows Player.");
#endif
    }

    readonly List<string> errors = new List<string>();
    string output;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-sampleAcceptanceOutput");
        if (index < 0 || index + 1 >= args.Length) { return; }
        var go = new GameObject("SamplePlayerAcceptance");
        DontDestroyOnLoad(go);
        go.AddComponent<SamplePlayerAcceptance>().output = args[index + 1];
    }

    void OnEnable() { Application.logMessageReceived += OnLog; }
    void OnDisable() { Application.logMessageReceived -= OnLog; }
    void OnLog(string message, string stack, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
        { errors.Add(message + "\n" + stack); }
    }
    static bool IsBaseGameCamera(Camera camera)
    {
        return camera != null && camera.isActiveAndEnabled && camera.cameraType == CameraType.Game &&
            (!camera.TryGetComponent<UniversalAdditionalCameraData>(out var data) || data.renderType == CameraRenderType.Base);
    }
    [Serializable] class CaptureCameraRecord
    { public string scene; public string camera; public string cameraScene; public string selection; public int baseCameraCount; public int screenBaseCameraCount; public bool expectedNoCamera; }
    [Serializable] sealed class FogPlayerCapture
    {
        public string scene;
        public bool radialCamera, targetsRestored;
        public List<string> renderedCameras = new();
    }
    [Serializable] sealed class FogOverlayControl
    {
        public bool restoredStackAndTargets;
        public List<string> baseOnlyCameras = new();
        public List<string> restoredCameras = new();
    }
    [Serializable] sealed class LoaderReceipt
    { public string scene; public string[] loadedScenes; public bool fadeObserved; public bool ready; }
    [Serializable] sealed class LoaderCaptureView
    {
        public string camera;
        public Vector3 position;
        public Quaternion rotation;
        public Vector2 lensShift, sensorSize;
        public float near, fieldOfView, focalLength;
        public bool physical, orthographic, radialCamera;
    }
    [Serializable] sealed class LoaderMotionReceipt
    {
        public int renderedFrame;
        public float[] wheelNormalizedTimes;
        public uint[] splashSeeds;
        public int[] splashParticleCounts;
        public float fixedWheelNormalizedTime;
        public string[] captures;
    }
    [Serializable] sealed class LoaderLayerReceipt
    {
        public int renderedFrame, pondRenderers, waterRenderers, mixedWaterRenderers, treeRenderers;
        public int terrainFoliage, shadowCameras, postProcessingCameras, splashRenderers;
        public LoaderWaterGeometryRecord[] waterGeometry;
        public string[] captures;
    }
    [Serializable] sealed class LoaderWaterGeometryRecord
    {
        public string group, renderer, mesh;
        public LoaderWaterMaterialRecord[] materials;
    }
    [Serializable] sealed class LoaderWaterMaterialRecord
    { public string name, shader; public bool shaderSupported; public int passCount; }
    [Serializable] sealed class FantasyVfxFloorRecord
    {
        public string renderer, mesh;
        public bool forceRenderingOffRestored;
        public LoaderWaterMaterialRecord[] materials;
    }
    [Serializable] class WaterCameraRecord
    { public string scene, camera, shader; public bool radialCamera; public float shaderTimeSeconds; }
    [Serializable] sealed class CompletionReceipt
    {
        public int sceneCount, failedScenes;
        public RuntimeEnvironment environment;
    }
    [Serializable] sealed class RuntimeEnvironment
    {
        public string platform, architecture, scriptingBackend, graphicsApi, unity;
    }
#if ENABLE_IL2CPP
    const string ScriptingBackend = "IL2CPP";
#elif ENABLE_MONO
    const string ScriptingBackend = "Mono";
#else
    const string ScriptingBackend = "Unknown";
#endif
    // EditorでGame Cameraが無いと観測したScene（Loader等）。読込とエラー0だけを確認し、画像は求めない。
    static readonly HashSet<string> ExpectedNoCamera = new HashSet<string>(
        (Environment.GetEnvironmentVariable("OMNI_ACCEPT_NO_CAMERA_SCENES") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries),
        StringComparer.Ordinal);
    [Serializable] sealed class GrassControlReceipt
    {
        public string scene, camera, reason;
        public int readyDraws, depthWidth, generatedBindings;
        public bool restored, captured, radialCamera;
        public GrassCaptureState captureState;
        public List<GrassShadowState> shadowStates = new();
    }

    [Serializable] sealed class GrassCaptureState
    {
        public Vector3 position;
        public Quaternion rotation;
        public float fieldOfView, aspect, nearClip, logicalNear, farClip, fogDensity, fogStart, fogEnd;
        public float focalLength, orthographicSize;
        public Vector2 sensorSize, lensShift;
        public Color fogColor;
        public bool fog, physical, orthographic;
        public string fogMode, gateFit;
        public string[] lights;
    }

    [Serializable] sealed class GrassShadowState
    {
        public string phase, pipeline, quality;
        public bool castGrassShadows, mainLightShadows, softShadows;
        public int cascadeCount, mainLightShadowmapResolution;
        public float shadowDistance, shadowDepthBias, shadowNormalBias, cameraAspect, cameraFar;
    }

    const string GrassControllerType = "Acetix.Grass.GrassInstancerController";
    const BindingFlags GrassFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static bool TrySetGrassNearView(Camera camera)
    {
        Vector3 forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
        if (forward == Vector3.zero) return false;
        Vector3 eye = camera.transform.position + forward * 3f;
        Vector3 subject = eye + forward * 3f;
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain.gameObject.scene != camera.gameObject.scene || terrain.terrainData == null) continue;
            Vector3 origin = terrain.GetPosition();
            Vector3 size = terrain.terrainData.size;
            float eyeX = (eye.x - origin.x) / size.x;
            float eyeZ = (eye.z - origin.z) / size.z;
            float subjectX = (subject.x - origin.x) / size.x;
            float subjectZ = (subject.z - origin.z) / size.z;
            if (eyeX < 0f || eyeX > 1f || eyeZ < 0f || eyeZ > 1f ||
                subjectX < 0f || subjectX > 1f || subjectZ < 0f || subjectZ > 1f) continue;
            eye.y = origin.y + terrain.terrainData.GetInterpolatedHeight(eyeX, eyeZ) + 0.8f;
            subject.y = origin.y + terrain.terrainData.GetInterpolatedHeight(subjectX, subjectZ) + 0.15f;
            camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(subject - eye));
            return true;
        }
        return false;
    }

#if UNITY_EDITOR
    // Editor Play Mode と Player で、同じ描画準備・影・近景の対照を使う。
    public static void CaptureGrassInEditor(Camera camera, string directory, bool standard, Action<string> completed)
    {
        var runner = new GameObject("Grass Editor acceptance capture").AddComponent<SamplePlayerAcceptance>();
        runner.output = directory;
        runner.StartCoroutine(runner.CaptureEditorGrass(camera, standard, completed));
    }

    IEnumerator CaptureEditorGrass(Camera camera, bool standard, Action<string> completed)
    {
        Directory.CreateDirectory(output);
        string scene = camera.gameObject.scene.path;
        File.WriteAllText(Path.Combine(output, "scene-0.camera.json"),
            JsonUtility.ToJson(new CaptureCameraRecord { scene = scene, camera = camera.name, cameraScene = scene }, true));
        var target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
        var request = new RenderPipeline.StandardRequest { destination = target };
        string failure = "";
        try
        {
            if (!RenderPipeline.SupportsRenderRequest(camera, request))
                failure = "The Grass camera does not support the Editor render request.";
            foreach (bool near in new[] { false, true })
            {
                if (failure.Length != 0) break;
                var capture = CaptureGrassControls(0, scene, camera, request, standard, near);
                using (capture as IDisposable)
                {
                    for (;;)
                    {
                        object frame;
                        try
                        {
                            if (!capture.MoveNext()) break;
                            frame = capture.Current;
                        }
                        catch (Exception error) { failure = error.ToString(); break; }
                        yield return frame;
                    }
                }
            }
        }
        finally
        {
            target.Release();
            Destroy(target);
        }
        if (failure.Length == 0 && errors.Count != 0) failure = string.Join("\n", errors);
        completed(failure);
    }
#endif

    IEnumerator CaptureGrassControls(int index, string scene, Camera camera, RenderPipeline.StandardRequest request,
                                     bool standard, bool nearView = false)
    {
        var controllers = SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>())
            .Where(item => item != null && item.GetType().FullName == GrassControllerType && item.isActiveAndEnabled)
            .ToArray();
        if (controllers.Length == 0) yield break;
        string prefix = Path.Combine(output, "scene-" + index + (nearView ? ".grass-near-" : ".grass-"));
        var receipt = new GrassControlReceipt { scene = scene, camera = camera.name, reason = "Grass controls did not complete." };
        Vector3 originalPosition = camera.transform.position;
        Quaternion originalRotation = camera.transform.rotation;
        bool movedCamera = false;
        float timeScale = Time.timeScale;
        object settings = null;
        FieldInfo shadowField = null, windField = null;
        float windSetting = 0f;
        int windId = Shader.PropertyToID("agr_windStrength");
        float globalWind = Shader.GetGlobalFloat(windId);
        try
        {
            if (controllers.Length != 1)
            {
                receipt.reason = "Expected exactly one active native Grass controller in the scene.";
                yield break;
            }
            var controller = controllers[0];
            Type type = controller.GetType();
            object currentSettings = type.GetField("_settings", GrassFields)?.GetValue(controller);
            FieldInfo shadows = currentSettings?.GetType().GetField("CastShadows", GrassFields);
            FieldInfo wind = currentSettings?.GetType().GetField("WindStrength", GrassFields);
            FieldInfo visible = type.GetField("_visibleInstancers", GrassFields);
            FieldInfo depth = type.GetField("_cameraDepthTexture", GrassFields);
            if (shadows?.FieldType != typeof(bool) || !(shadows.GetValue(currentSettings) is true) ||
                wind?.FieldType != typeof(float) || visible == null || depth == null)
            {
                receipt.reason = "Grass draw observations or the original shadow-enabled settings are unavailable.";
                yield break;
            }
            settings = currentSettings;
            shadowField = shadows;
            windSetting = (float)wind.GetValue(currentSettings);
            windField = wind;
            var radialDriver = camera.GetComponents<Behaviour>().FirstOrDefault(component => component != null &&
                component.isActiveAndEnabled && component.GetType().FullName == "Omni.RadialCamera");
            receipt.radialCamera = radialDriver != null;
            if (receipt.radialCamera == standard)
            {
                receipt.reason = "Selected Grass camera does not match the expected rendering mode.";
                yield break;
            }
            if (nearView && !(movedCamera = TrySetGrassNearView(camera)))
            {
                receipt.reason = "Could not locate the authored terrain below the close camera and its target.";
                yield break;
            }
            var drawType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("Omni.Generated.GrassIndirect.DrawResources", false))
                .FirstOrDefault(candidate => candidate != null);
            var bindings = drawType?.GetField("bindings", BindingFlags.Static | BindingFlags.NonPublic);
            wind.SetValue(currentSettings, 0f);
            Shader.SetGlobalFloat(windId, 0f);
            Time.timeScale = 0f;
            float deadline = Time.realtimeSinceStartup + 10f;
            int readyFrames = 0;
            while (readyFrames < 3 && Time.realtimeSinceStartup < deadline)
            {
                SampleCameraCapture.Submit(camera, request);
                yield return null;
                receipt.readyDraws = (visible.GetValue(controller) as ICollection)?.Count ?? 0;
                receipt.depthWidth = (depth.GetValue(controller) as Texture)?.width ?? 0;
                receipt.generatedBindings = (bindings?.GetValue(null) as ICollection)?.Count ?? 0;
                readyFrames = receipt.readyDraws > 0 && receipt.depthWidth > 4 &&
                    (standard ? receipt.generatedBindings == 0 : receipt.generatedBindings > 0)
                    ? readyFrames + 1 : 0;
            }
            if (readyFrames < 3)
            {
                receipt.reason = "Grass did not reach drawable state with camera depth.";
                yield break;
            }
            float logicalNear = camera.nearClipPlane;
            if (radialDriver != null)
            {
                object effectiveNear = radialDriver.GetType().GetProperty("EffectiveNearClip")?.GetValue(radialDriver);
                MethodInfo toFloat = effectiveNear?.GetType().GetMethod("TryToFloat", new[] { typeof(float).MakeByRefType() });
                object[] args = { 0f };
                if (toFloat == null || !(bool)toFloat.Invoke(effectiveNear, args))
                {
                    receipt.reason = "Could not observe the logical Near of the Grass camera.";
                    yield break;
                }
                logicalNear = (float)args[0];
            }
            receipt.captureState = new GrassCaptureState { position = camera.transform.position, rotation = camera.transform.rotation,
                fieldOfView = camera.fieldOfView, aspect = camera.aspect, nearClip = camera.nearClipPlane, logicalNear = logicalNear,
                farClip = camera.farClipPlane,
                physical = camera.usePhysicalProperties, orthographic = camera.orthographic,
                focalLength = camera.focalLength, orthographicSize = camera.orthographicSize, sensorSize = camera.sensorSize,
                lensShift = camera.lensShift, gateFit = camera.gateFit.ToString(),
                fog = RenderSettings.fog, fogMode = RenderSettings.fogMode.ToString(), fogDensity = RenderSettings.fogDensity,
                fogStart = RenderSettings.fogStartDistance, fogEnd = RenderSettings.fogEndDistance, fogColor = RenderSettings.fogColor,
                lights = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Light>())
                    .Where(light => light.isActiveAndEnabled)
                    .Select(light => FormattableString.Invariant($"{light.name}|{light.type}|{light.intensity:R}|{light.color.ToString("G9")}|{light.shadows}|{light.shadowStrength:R}|{light.transform.position.ToString("G9")}|{light.transform.rotation.ToString("G9")}"))
                    .OrderBy(value => value, StringComparer.Ordinal).ToArray() };
            string[] phases = { "on", "repeat", "shadow-off", "grass-off", "return" };
            foreach (string phase in phases)
            {
                if (phase == "shadow-off") shadows.SetValue(currentSettings, false);
                if (phase == "grass-off") controller.enabled = false;
                if (phase == "return")
                {
                    controller.enabled = true;
                    shadows.SetValue(currentSettings, true);
                }
                for (int frame = 0; frame < 5; frame++)
                {
                    SampleCameraCapture.Submit(camera, request);
                    yield return null;
                }
                if (!Equals(wind.GetValue(currentSettings), 0f) || Shader.GetGlobalFloat(windId) != 0f)
                {
                    receipt.reason = "Grass wind changed during the fixed-wind controls.";
                    yield break;
                }
                using var clock = SampleCaptureClock.Begin(camera);
                void ObserveGrassShadowState(ScriptableRenderContext context, Camera renderedCamera)
                {
                    if (renderedCamera != camera || GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline)
                        return;
                    receipt.shadowStates.Add(new GrassShadowState
                    {
                        phase = phase, pipeline = pipeline.name, quality = QualitySettings.names[QualitySettings.GetQualityLevel()],
                        castGrassShadows = controller.enabled && shadows.GetValue(currentSettings) is true,
                        mainLightShadows = pipeline.supportsMainLightShadows, softShadows = pipeline.supportsSoftShadows,
                        cascadeCount = pipeline.shadowCascadeCount, mainLightShadowmapResolution = pipeline.mainLightShadowmapResolution,
                        shadowDistance = pipeline.shadowDistance, shadowDepthBias = pipeline.shadowDepthBias,
                        shadowNormalBias = pipeline.shadowNormalBias, cameraAspect = camera.aspect, cameraFar = camera.farClipPlane
                    });
                }
                RenderPipelineManager.beginCameraRendering += ObserveGrassShadowState;
                try { clock.Submit(camera, request); }
                finally { RenderPipelineManager.beginCameraRendering -= ObserveGrassShadowState; }
                var capture = clock.Receipt(phase, Path.GetFileName(prefix + phase + ".png"), 1);
                WriteRenderTexturePng(request.destination, prefix + phase + ".png");
                File.WriteAllText(prefix + phase + ".clock.json", JsonUtility.ToJson(capture, true));
            }
            receipt.captured = true;
            receipt.reason = "";
        }
        finally
        {
            if (movedCamera) camera.transform.SetPositionAndRotation(originalPosition, originalRotation);
            shadowField?.SetValue(settings, true);
            foreach (var controller in controllers) controller.enabled = true;
            windField?.SetValue(settings, windSetting);
            Shader.SetGlobalFloat(windId, globalWind);
            Time.timeScale = timeScale;
            receipt.restored = controllers.All(controller => controller.enabled) &&
                (shadowField == null || shadowField.GetValue(settings) is true) && Time.timeScale == timeScale &&
                (windField == null || Equals(windField.GetValue(settings), windSetting)) && Shader.GetGlobalFloat(windId) == globalWind &&
                (!movedCamera || (camera.transform.position == originalPosition && camera.transform.rotation == originalRotation));
            File.WriteAllText(prefix + "controls.json", JsonUtility.ToJson(receipt, true));
        }
    }

    public static void WriteRenderTexturePng(RenderTexture target, string path)
    {
        RenderTexture previous = RenderTexture.active;
        var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        try
        {
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            pixels.Apply();
            File.WriteAllBytes(path, pixels.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = previous;
            // Editor の撮影は Play Mode の外からも呼ぶ。
            if (Application.isPlaying) Destroy(pixels); else DestroyImmediate(pixels);
        }
    }

    static void CaptureFogOverlayControl(Camera camera, RenderPipeline.StandardRequest request, RenderTexture target, string prefix)
    {
        var stack = camera.GetUniversalAdditionalCameraData().cameraStack;
        if (stack == null || !stack.Any(overlay => overlay && overlay.isActiveAndEnabled))
            throw new InvalidOperationException("Transparent fog requires an active overlay camera.");
        var original = stack.ToArray();
        var cameras = original.Where(overlay => overlay).Prepend(camera).ToArray();
        var targets = cameras.Select(item => item.targetTexture).ToArray();
        var evidence = new FogOverlayControl();
        try
        {
            stack.Clear();
            Capture("base-only", evidence.baseOnlyCameras);
        }
        finally
        {
            stack.Clear();
            stack.AddRange(original);
        }
        Capture("overlay-restored", evidence.restoredCameras);
        evidence.restoredStackAndTargets = stack.SequenceEqual(original) &&
            cameras.Select(item => item.targetTexture).SequenceEqual(targets);
        File.WriteAllText(prefix + "-fog-overlay.json", JsonUtility.ToJson(evidence, true));

        void Capture(string condition, List<string> renderedCameras)
        {
            string path = prefix + "-fog-" + condition;
            using var clock = SampleCaptureClock.Begin(camera);
            void Observe(ScriptableRenderContext _, Camera rendered)
            {
                if (cameras.Contains(rendered)) renderedCameras.Add(rendered.name);
            }
            RenderPipelineManager.beginCameraRendering += Observe;
            try { clock.Submit(camera, request); }
            finally { RenderPipelineManager.beginCameraRendering -= Observe; }
            var timing = clock.Receipt(condition, Path.GetFileName(path) + ".png", 1);
            WriteRenderTexturePng(target, path + ".png");
            File.WriteAllText(path + ".clock.json", JsonUtility.ToJson(timing, true));
        }
    }

    static void CaptureFantasyVfxFloorControl(Scene scene, Camera camera, RenderPipeline.StandardRequest request, string prefix)
    {
        MeshRenderer floor = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
            .Single(renderer => renderer.name == "Plane" && renderer.enabled && renderer.gameObject.activeInHierarchy);
        var evidence = new FantasyVfxFloorRecord
        {
            renderer = floor.name,
            mesh = floor.GetComponent<MeshFilter>()?.sharedMesh?.name,
            materials = floor.sharedMaterials.Select(material => new LoaderWaterMaterialRecord
            {
                name = material ? material.name : "",
                shader = material && material.shader ? material.shader.name : "",
                shaderSupported = material && material.shader && material.shader.isSupported,
                passCount = material ? material.passCount : 0,
            }).ToArray(),
        };
        bool original = floor.forceRenderingOff;
        Capture("visible");
        try
        {
            floor.forceRenderingOff = true;
            Capture("hidden");
        }
        finally
        {
            floor.forceRenderingOff = original;
        }
        Capture("restored");
        evidence.forceRenderingOffRestored = floor.forceRenderingOff == original;
        File.WriteAllText(prefix + ".json", JsonUtility.ToJson(evidence, true));

        void Capture(string condition)
        {
            string path = prefix + "-" + condition;
            using var clock = SampleCaptureClock.Begin(camera);
            clock.Submit(camera, request);
            WriteRenderTexturePng(request.destination, path + ".png");
            var timing = clock.Receipt(condition, Path.GetFileName(path) + ".png", 1);
            File.WriteAllText(path + ".clock.json", JsonUtility.ToJson(timing, true));
        }
    }

    [Serializable] sealed class PlayerSceneTiming
    {
        public string scene;
        public bool reusedStartupScene;
        public string startedAt = DateTimeOffset.UtcNow.ToString("O");
        public string endedAt;
        public string status;
        public double totalSeconds;
        public double loadSeconds;
        public double setupSeconds = -1;
        public double settleSeconds = -1;
        public double captureSeconds = -1;
        public double grassSeconds = -1;
        public double cleanupSeconds = -1;
    }

    void SaveSceneTiming(int index, PlayerSceneTiming timing, Stopwatch clock, string status)
    {
        timing.totalSeconds = clock.Elapsed.TotalSeconds;
        timing.endedAt = DateTimeOffset.UtcNow.ToString("O");
        timing.status = status;
        File.WriteAllText(Path.Combine(output, "scene-" + index + ".timing.json"), JsonUtility.ToJson(timing, true));
    }

    IEnumerator ObserveFantasyLoader(Scene scene, LoaderReceipt receipt)
    {
        var groups = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<CanvasGroup>(true)).ToArray();
        if (groups.Length != 1)
        {
            errors.Add("Fantasy Loader does not have its authored fade panel.");
            yield break;
        }
        var expected = new HashSet<string>(Enumerable.Range(0, SceneManager.sceneCountInBuildSettings)
            .Select(SceneUtility.GetScenePathByBuildIndex), StringComparer.Ordinal);
        var group = groups[0];
        float deadline = Time.realtimeSinceStartup + 60f;
        while (Time.realtimeSinceStartup < deadline)
        {
            receipt.loadedScenes = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                .Where(loaded => loaded.isLoaded).Select(loaded => loaded.path).ToArray();
            bool allLoaded = receipt.loadedScenes.Length == expected.Count && expected.SetEquals(receipt.loadedScenes);
            receipt.fadeObserved = group && group.gameObject.activeInHierarchy && group.alpha <= 0.1f;
            receipt.ready = allLoaded && receipt.fadeObserved;
            if (receipt.ready) yield break;
            yield return null;
        }
        errors.Add("Fantasy Loader timed out before loading its additive scenes and fading the panel.");
    }

    // Fantasy Loader の診断対照。通常撮影の直後、同じ描画フレームで水車と水しぶきを個別に切り替えます。
    void CaptureFantasyLoaderMotion(Camera camera, RenderPipeline.StandardRequest request, string prefix)
    {
        const string wheelClip = "WaterWheel_Spin";
        const string splashGraph = "VFX_Waterwheel";
        const float fixedWheelTime = 0.25f;
        var roots = camera.gameObject.scene.GetRootGameObjects();
        int wheelState = Animator.StringToHash("Base Layer." + wheelClip);
        var wheels = roots.SelectMany(root => root.GetComponentsInChildren<Animator>())
            .Where(item => item.isActiveAndEnabled && item.runtimeAnimatorController != null && item.HasState(0, wheelState))
            .Select(item => (Animator: item, State: item.GetCurrentAnimatorStateInfo(0), item.speed, item.cullingMode))
            .ToArray();
        var splashes = roots.SelectMany(root => root.GetComponentsInChildren<VisualEffect>())
            .Where(item => item.isActiveAndEnabled && item.visualEffectAsset && item.visualEffectAsset.name == splashGraph)
            .ToArray();
        var renderers = splashes.Select(item => item.GetComponent<Renderer>()).Distinct().ToArray();
        if (wheels.Length == 0 || wheels.Any(item => item.State.fullPathHash != wheelState || item.Animator.IsInTransition(0)) ||
            renderers.Length == 0 || renderers.Any(item => !item || item.forceRenderingOff))
            throw new InvalidOperationException("Fantasy Loader motion control needs the active waterwheel state and splash renderers.");

        var receipt = new LoaderMotionReceipt
        {
            renderedFrame = Time.frameCount, fixedWheelNormalizedTime = fixedWheelTime,
            wheelNormalizedTimes = wheels.Select(item => item.State.normalizedTime).ToArray(),
            splashSeeds = splashes.Select(item => item.startSeed).ToArray(),
            splashParticleCounts = splashes.Select(item => item.aliveParticleCount).ToArray(),
            captures = new[] { "splashes-hidden", "wheel-fixed", "both", "restored" },
        };
        using var clock = SampleCaptureClock.Begin(camera, 1f);
        void Capture(string condition)
        {
            string file = prefix + ".loader-" + condition + ".png";
            clock.Submit(camera, request);
            WriteRenderTexturePng(request.destination, file);
        }

        bool wheelChanged = false;
        try
        {
            foreach (var renderer in renderers) renderer.forceRenderingOff = true;
            Capture("splashes-hidden");
            foreach (var renderer in renderers) renderer.forceRenderingOff = false;

            wheelChanged = true;
            foreach (var wheel in wheels)
            {
                wheel.Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                wheel.Animator.speed = 0f;
                wheel.Animator.Play(wheelState, 0, fixedWheelTime);
                wheel.Animator.Update(0f);
                if (Mathf.Abs(wheel.Animator.GetCurrentAnimatorStateInfo(0).normalizedTime - fixedWheelTime) > 0.0001f)
                    throw new InvalidOperationException("Fantasy Loader did not freeze the waterwheel at the requested phase.");
            }
            Capture("wheel-fixed");
            foreach (var renderer in renderers) renderer.forceRenderingOff = true;
            Capture("both");
            if (Environment.GetEnvironmentVariable("OMNI_ACCEPT_LOADER_LAYER_CONTROLS") == "1")
            {
                foreach (var renderer in renderers) renderer.forceRenderingOff = false;
                CaptureFantasyLoaderLayers(camera, roots, renderers, Capture, prefix);
            }
        }
        finally
        {
            foreach (var renderer in renderers) renderer.forceRenderingOff = false;
            if (wheelChanged)
            {
                foreach (var wheel in wheels)
                {
                    wheel.Animator.Play(wheelState, 0, wheel.State.normalizedTime);
                    wheel.Animator.Update(0f);
                    wheel.Animator.speed = wheel.speed;
                    wheel.Animator.cullingMode = wheel.cullingMode;
                }
            }
        }
        Capture("restored");
        File.WriteAllText(prefix + ".loader-motion.json", JsonUtility.ToJson(receipt, true));
    }

    // Fantasy の原本は編集せず、水車の位相を固定したまま、各要素の画面への寄与を撮ります。
    static void CaptureFantasyLoaderLayers(Camera camera, GameObject[] roots, Renderer[] splashes,
        Action<string> capture, string prefix)
    {
        var meshes = roots.SelectMany(root => root.GetComponentsInChildren<MeshRenderer>())
            .Where(renderer => renderer.enabled && !renderer.forceRenderingOff).ToArray();
        bool IsWater(Material material) => material && material.name is "Pond" or "WaterLake" or "WaterStream";
        var water = meshes.Where(renderer => renderer.sharedMaterials.Any(IsWater)).ToArray();
        var pond = water.Where(renderer => renderer.sharedMaterials.Any(material => material &&
            material.name == "Pond")).ToArray();
        var trees = meshes.Where(renderer => renderer.sharedMaterials.Any(material => material &&
            (material.name.EndsWith("_Billboard_Mat", StringComparison.Ordinal) ||
             (material.shader && material.shader.name == "Shader Graphs/CustomTree")))).ToArray();
        var terrain = roots.SelectMany(root => root.GetComponentsInChildren<Terrain>())
            .Where(item => item.isActiveAndEnabled && item.drawTreesAndFoliage).ToArray();
        var cameraStack = new HashSet<UniversalAdditionalCameraData>();
        if (camera.TryGetComponent(out UniversalAdditionalCameraData baseData))
        {
            cameraStack.Add(baseData);
            if (baseData.renderType == CameraRenderType.Base && baseData.cameraStack != null)
                foreach (var overlay in baseData.cameraStack)
                    if (overlay && overlay.isActiveAndEnabled &&
                        overlay.TryGetComponent(out UniversalAdditionalCameraData data))
                        cameraStack.Add(data);
        }
        var shadowCameras = cameraStack.Where(data => data.renderShadows).ToArray();
        var postProcessingCameras = cameraStack.Where(data => data.renderPostProcessing).ToArray();
        bool observeWaterGeometry = Environment.GetEnvironmentVariable("OMNI_ACCEPT_LOADER_WATER_GEOMETRY") == "1";
        var geometry = new List<LoaderWaterGeometryRecord>();
        var captures = new List<string>();

        void CaptureLayer(string condition)
        {
            capture("layers-" + condition);
            captures.Add(condition);
        }

        void CaptureHidden(Renderer[] subjects, string condition)
        {
            try
            {
                foreach (var renderer in subjects) renderer.forceRenderingOff = true;
                CaptureLayer(condition);
            }
            finally
            {
                foreach (var renderer in subjects) renderer.forceRenderingOff = false;
            }
        }

        void CaptureWaterGeometry(string objectName, string condition)
        {
            var subjects = meshes.Where(renderer =>
            {
                for (Transform part = renderer.transform; part; part = part.parent)
                    if (part.name == objectName)
                        return true;
                return false;
            }).ToArray();
            foreach (var renderer in subjects)
            {
                geometry.Add(new LoaderWaterGeometryRecord
                {
                    group = objectName, renderer = renderer.name,
                    mesh = renderer.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh
                        ? filter.sharedMesh.name : string.Empty,
                    materials = renderer.sharedMaterials.Select(material => new LoaderWaterMaterialRecord
                    {
                        name = material ? material.name : string.Empty,
                        shader = material && material.shader ? material.shader.name : string.Empty,
                        shaderSupported = material && material.shader && material.shader.isSupported,
                        passCount = material ? material.passCount : 0,
                    }).ToArray(),
                });
            }
            CaptureHidden(subjects, condition);
        }

        CaptureLayer("base");
        CaptureHidden(pond, "pond-hidden");
        CaptureHidden(water, "water-hidden");
        if (observeWaterGeometry)
        {
            CaptureWaterGeometry("Terrain_Rivers", "river-geometry-hidden");
            CaptureWaterGeometry("underwaterPlane", "underwater-plane-hidden");
        }
        CaptureHidden(splashes, "splashes-hidden");
        CaptureHidden(trees, "tree-meshes-hidden");
        try
        {
            foreach (var item in terrain) item.drawTreesAndFoliage = false;
            CaptureLayer("terrain-foliage-hidden");
        }
        finally
        {
            foreach (var item in terrain) item.drawTreesAndFoliage = true;
        }
        try
        {
            foreach (var data in shadowCameras) data.renderShadows = false;
            CaptureLayer("camera-shadows-off");
            CaptureHidden(trees, "tree-meshes-hidden-shadows-off");
        }
        finally
        {
            foreach (var data in shadowCameras) data.renderShadows = true;
        }
        try
        {
            foreach (var data in postProcessingCameras) data.renderPostProcessing = false;
            CaptureLayer("post-processing-off");
        }
        finally
        {
            foreach (var data in postProcessingCameras) data.renderPostProcessing = true;
        }
        CaptureLayer("restored");
        var receipt = new LoaderLayerReceipt
        {
            renderedFrame = Time.frameCount,
            pondRenderers = pond.Length, waterRenderers = water.Length,
            mixedWaterRenderers = water.Count(renderer => renderer.sharedMaterials.Any(material => material && !IsWater(material))),
            treeRenderers = trees.Length, terrainFoliage = terrain.Length,
            shadowCameras = shadowCameras.Length, postProcessingCameras = postProcessingCameras.Length,
            splashRenderers = splashes.Length,
            waterGeometry = geometry.ToArray(), captures = captures.ToArray(),
        };
        File.WriteAllText(prefix + ".loader-layers.json", JsonUtility.ToJson(receipt, true));
    }

    [Serializable]
    sealed class VfxPlayerReceipt
    {
        public string scene, camera;
        public int graphCount;
        public float simulationSeconds = 1f;
        public bool radial, taaHistoryReset;
        public long[] frameParticleCounts;
    }

    public static uint FixedVfxSeed(int effectIndex) => 172768u + (uint)effectIndex;

    public static void PrepareFixedVfx(VisualEffect[] effects, uint simulationFrames = 60)
    {
        for (int index = 0; index < effects.Length; index++)
        {
            var effect = effects[index];
            effect.resetSeedOnPlay = false;
            effect.startSeed = FixedVfxSeed(index);
            effect.Reinit();
            effect.pause = true;
            effect.Simulate(1f / 60f, simulationFrames);
        }
    }

    IEnumerator CapturePlayerVfx(int index, Scene scene, Camera camera)
    {
        var effects = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<VisualEffect>())
            .Where(effect => effect.isActiveAndEnabled && effect.visualEffectAsset).ToArray();
        var renderers = effects.Select(effect => effect.GetComponent<Renderer>())
            .Where(renderer => renderer && !renderer.forceRenderingOff).Distinct().ToArray();
        bool radial = camera.GetComponents<Behaviour>().Any(component => component && component.isActiveAndEnabled &&
            component.GetType().FullName == "Omni.RadialCamera");
        if (!radial || effects.Length == 0 || renderers.Length == 0 ||
            !camera.TryGetComponent<UniversalAdditionalCameraData>(out var cameraData) ||
            cameraData.antialiasing != AntialiasingMode.TemporalAntiAliasing)
            throw new InvalidOperationException("VFX capture needs the converted camera, authored TAA and active graph renderers.");

        const int stabilizeFrames = 12;
        string[] phases = { "shown", "shown-repeat", "hidden", "hidden-repeat", "restored-transition", "restored" };
        string prefix = Path.Combine(output, "scene-" + index + "-vfx");
        var receipt = new VfxPlayerReceipt { scene = scene.path, camera = camera.name, radial = radial,
            graphCount = effects.Length, frameParticleCounts = new long[phases.Length] };
        var originalTarget = camera.targetTexture;
        var originalTaa = cameraData.taaSettings;
        using var clock = SampleCaptureClock.Begin(camera);
        var target = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGB32);
        int firstFrame = Time.frameCount, lastFrame = -1, phase = 0;
        Exception failure = null;
        try
        {
            target.Create();
            camera.targetTexture = target;
            PrepareFixedVfx(effects);
            RenderPipelineManager.beginCameraRendering += BeginFrame;
            RenderPipelineManager.endCameraRendering += EndFrame;
            float deadline = Time.realtimeSinceStartup + 75f;
            while (phase < phases.Length && failure == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (failure != null) throw failure;
            if (phase != phases.Length) throw new TimeoutException("VFX Player did not render all six fixed-time frames.");
            File.WriteAllText(prefix + ".json", JsonUtility.ToJson(receipt, true));
        }
        finally
        {
            RenderPipelineManager.beginCameraRendering -= BeginFrame;
            RenderPipelineManager.endCameraRendering -= EndFrame;
            foreach (var renderer in renderers) if (renderer) renderer.forceRenderingOff = false;
            cameraData.taaSettings = originalTaa;
            camera.targetTexture = originalTarget;
            target.Release();
            Destroy(target);
        }

        void BeginFrame(ScriptableRenderContext _, Camera rendering)
        {
            if (rendering != camera || Time.frameCount - firstFrame < stabilizeFrames) return;
            cameraData.resetHistory = true;
            receipt.taaHistoryReset = true;
        }

        void EndFrame(ScriptableRenderContext _, Camera rendering)
        {
            if (rendering != camera || phase == phases.Length || failure != null || Time.frameCount == lastFrame ||
                Time.frameCount - firstFrame < stabilizeFrames)
                return;
            lastFrame = Time.frameCount;
            try
            {
                receipt.frameParticleCounts[phase] = effects.Sum(effect => (long)effect.aliveParticleCount);
                string file = prefix + "-" + phases[phase];
                var timing = clock.Receipt(phases[phase], Path.GetFileName(file + ".png"), 1, lastFrame);
                WriteRenderTexturePng(target, file + ".png");
                File.WriteAllText(file + ".clock.json", JsonUtility.ToJson(timing, true));
                phase++;
                if (phase < phases.Length)
                    foreach (var renderer in renderers) renderer.forceRenderingOff = phase == 2 || phase == 3;
            }
            catch (Exception error) { failure = error; }
        }
    }

    IEnumerator MeasureTerrainPlayer(string exhibit)
    {
        var scene = SceneManager.GetActiveScene();
        if (scene.name != "TerrainURP" || SceneManager.sceneCountInBuildSettings != 1)
            throw new InvalidOperationException("Expected the dedicated TerrainURP Player.");
        var roots = scene.GetRootGameObjects();
        var showcase = roots.SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>())
            .Single(item => item && item.GetType().Name == "SamplesShowcase");
        var displays = (GameObject[])showcase.GetType().GetField("samplesPrefabs").GetValue(showcase);
        var viewpoint = displays.Single(item => item.name == exhibit).transform.Find("ViewPoint");
        var camera = (Camera)showcase.GetType().GetField("gameViewCamera").GetValue(showcase);
        if (!camera) camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>()).Single(IsBaseGameCamera);
        var terrain = roots.SelectMany(root => root.GetComponentsInChildren<Terrain>())
            .Single(t => t.materialTemplate && t.materialTemplate.shader.name == "Terrain/CSNOH Parallax Height");
        showcase.StopAllCoroutines();
        showcase.enabled = false;
        camera.transform.SetPositionAndRotation(viewpoint.position, viewpoint.rotation);
        string requestedFar = Environment.GetEnvironmentVariable("OMNI_ACCEPT_TERRAIN_LOGICAL_FAR");
        var radialCamera = camera.GetComponents<MonoBehaviour>().SingleOrDefault(b => b && b.GetType().Name == "RadialCamera");
        if (!string.IsNullOrEmpty(requestedFar))
            SetTerrainLogicalFar(radialCamera, float.Parse(requestedFar, System.Globalization.CultureInfo.InvariantCulture));
        Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        for (int warm = 0; warm < 120; warm++) yield return null;
        if (Screen.width != 1920 || Screen.height != 1080)
            throw new InvalidOperationException($"Requested 1920x1080, actual {Screen.width}x{Screen.height}.");
        using var clock = SampleCaptureClock.Begin(camera, 1f);
        bool nativeDuringDraw = false;
        int callbacks = 0;
        clock.ObservePrimaryCamera = (_, _) => { nativeDuringDraw = terrain.drawHeightmap; callbacks++; };
        var renderCategory = Unity.Profiling.ProfilerCategory.Render;
        var memoryCategory = Unity.Profiling.ProfilerCategory.Memory;
        var timeCategory = Unity.Profiling.ProfilerCategory.Internal;
        var counters = new[] { (renderCategory, "Draw Calls Count"), (renderCategory, "Triangles Count"),
            (renderCategory, "Instanced Batched Draw Calls Count"), (renderCategory, "Instanced Batches Count"),
            (memoryCategory, "Mesh Memory"), (memoryCategory, "Texture Memory"),
            (timeCategory, "CPU Main Thread Frame Time"), (timeCategory, "CPU Render Thread Frame Time"), (timeCategory, "GPU Frame Time") };
        var recorders = counters.Select(c => Unity.Profiling.ProfilerRecorder.StartNew(c.Item1, c.Item2)).ToArray();
        var timing = new FrameTiming[1];
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            void CaptureTerrainFrame(string file)
            {
                var image = RenderTexture.GetTemporary(640, 360, 24, RenderTextureFormat.ARGB32);
                var previous = RenderTexture.active;
                try
                {
                    var request = new RenderPipeline.StandardRequest { destination = image };
                    clock.Submit(camera, request);
                    clock.Submit(camera, request);
                    WriteRenderTexturePng(image, Path.Combine(output, file));
                }
                finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(image); }
            }
            CaptureTerrainFrame("view.png");
            for (int repeat = 0; repeat < 3; repeat++)
            {
                var observedFrames = new int[180];
                var timings = new FrameTiming[180];
                var values = new long?[180, counters.Length];
                ulong lastStamp = 0;
                for (int frame = 0; frame < 240; frame++)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    yield return null;
                    if (frame < 60) continue;
                    int i = frame - 60;
                    observedFrames[i] = Time.frameCount;
                    if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].frameStartTimestamp != lastStamp)
                    {
                        timings[i] = timing[0];
                        lastStamp = timing[0].frameStartTimestamp;
                    }
                    for (int j = 0; j < recorders.Length; j++)
                        if (recorders[j].Valid && recorders[j].Count > 0) values[i, j] = recorders[j].LastValue;
                }
                var rows = new List<string>(181) { "frame,timestamp,mainMs,renderMs,gpuMs," + string.Join(",", counters.Select(c => c.Item2)) };
                for (int i = 0; i < observedFrames.Length; i++)
                {
                    var t = timings[i];
                    string Ms(double value) => value > 0 ? value.ToString("R", culture) : "";
                    var measured = new string[counters.Length];
                    for (int j = 0; j < counters.Length; j++) measured[j] = values[i,j]?.ToString(culture) ?? "";
                    rows.Add(string.Join(",", observedFrames[i].ToString(culture), t.frameStartTimestamp.ToString(culture),
                        Ms(t.cpuMainThreadFrameTime), Ms(t.cpuRenderThreadFrameTime), Ms(t.gpuFrameTime), string.Join(",", measured)));
                }
                File.WriteAllLines(Path.Combine(output, $"frames-{repeat + 1}.csv"), rows);
            }
            if (Vector3.Distance(camera.transform.position, viewpoint.position) > 0.001f ||
                Quaternion.Angle(camera.transform.rotation, viewpoint.rotation) > 0.01f || callbacks == 0)
                throw new InvalidOperationException("The authored camera was not stable and active during measurement.");
            File.WriteAllLines(Path.Combine(output, "terrain-conditions.txt"), new[] {
                $"scene={scene.path}; exhibit={exhibit}; camera={camera.name}; position={camera.transform.position:R}; rotation={camera.transform.rotation:R}",
                $"width={Screen.width}; height={Screen.height}; shaderTime=1; frameCallbacks={callbacks}; quality={QualitySettings.names[QualitySettings.GetQualityLevel()]}",
                $"gpu={SystemInfo.graphicsDeviceName}; graphicsApi={SystemInfo.graphicsDeviceType}; unity={Application.unityVersion}",
                $"fov={camera.fieldOfView:R}; near={camera.nearClipPlane:R}; far={camera.farClipPlane:R}; nativeDuringDraw={nativeDuringDraw}; terrainDrawInstanced={terrain.drawInstanced}; pixelError={terrain.heightmapPixelError:R}",
                $"logicalNear={radialCamera?.GetType().GetProperty("EffectiveNearClip")?.GetValue(radialCamera)}; logicalFar={radialCamera?.GetType().GetProperty("EffectiveFarClip")?.GetValue(radialCamera)}",
                $"meshBytesLoaded={Resources.FindObjectsOfTypeAll<Mesh>().Sum(m => UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(m))}; textureBytesLoaded={Resources.FindObjectsOfTypeAll<Texture>().Sum(t => UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(t))}" });
            File.WriteAllLines(Path.Combine(output, "counter-units.txt"), counters.Select((c, i) =>
                c.Item2 + "=" + (recorders[i].Valid ? recorders[i].UnitType.ToString() : "Unavailable")));
            var visibilityRows = new List<string> { "state,frame," + string.Join(",", counters.Take(4).Select(c => c.Item2)) };
            bool originalActive = terrain.gameObject.activeSelf;
            try
            {
                foreach (string state in new[] { "shown", "hidden", "restored" })
                {
                    terrain.gameObject.SetActive(state != "hidden");
                    for (int i = 0; i < 15; ++i)
                    {
                        yield return null;
                        if (i < 10) continue;
                        visibilityRows.Add(state + "," + Time.frameCount.ToString(culture) + "," +
                            string.Join(",", recorders.Take(4).Select(r => r.Valid && r.Count > 0 ? r.LastValue.ToString(culture) : "")));
                    }
                    yield return new WaitForEndOfFrame();
                    var frame = ScreenCapture.CaptureScreenshotAsTexture();
                    try
                    {
                        if (!frame || frame.width != Screen.width || frame.height != Screen.height)
                            throw new InvalidOperationException("The measured backbuffer capture is incomplete.");
                        File.WriteAllBytes(Path.Combine(output, state + "-1920x1080.png"), frame.EncodeToPNG());
                    }
                    finally { if (frame) Destroy(frame); }
                    if (state != "shown") CaptureTerrainFrame(state + ".png");
                }
            }
            finally { terrain.gameObject.SetActive(originalActive); }
            File.WriteAllLines(Path.Combine(output, "visibility-counters.csv"), visibilityRows);
        }
        finally { foreach (var recorder in recorders) recorder.Dispose(); }
    }

    // The capture harness also compiles in the original project before Omni is installed.
    public static void SetTerrainLogicalFar(MonoBehaviour radialCamera, float far)
    {
        if (!radialCamera || !(far > 0) || !float.IsFinite(far))
            throw new ArgumentException("The far sweep requires an active RadialCamera and a finite positive distance.");
        var field = radialCamera.GetType().GetField("farClip");
        var wrap = field.FieldType.GetMethods().Single(m => m.Name == "op_Implicit" && m.ReturnType == field.FieldType);
        var scalar = wrap.GetParameters()[0].ParameterType;
        object[] args = { far, null };
        if (!(bool)scalar.GetMethod("TryFromFloat").Invoke(null, args)) throw new ArgumentOutOfRangeException(nameof(far));
        field.SetValue(radialCamera, wrap.Invoke(null, new[] { args[1] }));
        if (!args[1].Equals(radialCamera.GetType().GetProperty("EffectiveFarClip").GetValue(radialCamera)))
            throw new InvalidOperationException("The requested logical Far was not applied.");
    }

    IEnumerator Start()
    {
        Directory.CreateDirectory(output);
        try { AssertAcceptanceIsolation(output); }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(output, "isolation-error.txt"), error.ToString());
            Application.Quit(1);
            yield break;
        }
        string terrainExhibit = Environment.GetEnvironmentVariable("OMNI_ACCEPT_TERRAIN_EXHIBIT");
        if (!string.IsNullOrEmpty(terrainExhibit))
        {
            using var measurement = (IDisposable)MeasureTerrainPlayer(terrainExhibit);
            var iteration = (IEnumerator)measurement;
            while (true)
            {
                bool more;
                try { more = iteration.MoveNext(); }
                catch (Exception error) { errors.Add(error.ToString()); break; }
                if (!more) break;
                yield return iteration.Current;
            }
            File.WriteAllLines(Path.Combine(output, "terrain-errors.txt"), errors);
            Application.Quit(errors.Count == 0 ? 0 : 1);
            yield break;
        }
        int failed = 0;
        bool originalFantasy = SceneUtility.GetBuildIndexByScenePath(FantasyOriginalVfxTestScene) >= 0;
        for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
        {
            errors.Clear();
            string path = SceneUtility.GetScenePathByBuildIndex(i);
            string fantasyDemo = FantasyDemoForLoader(path, originalFantasy);
            Scene active = SceneManager.GetActiveScene();
            // Reuse the authored startup scene when it is already the first scene to verify.
            bool reuseStartup = i == 0 && active.isLoaded && active.buildIndex == i && StringComparer.Ordinal.Equals(active.path, path);
            var timing = new PlayerSceneTiming { scene = path, reusedStartupScene = reuseStartup };
            var sceneClock = Stopwatch.StartNew();
            var operationClock = Stopwatch.StartNew();
            if (fantasyDemo != null && !reuseStartup)
            {
                File.WriteAllLines(Path.Combine(output, "scene-" + i + ".errors.txt"), new[]
                { "Fantasy Loader must already be running as the startup scene." });
                failed++;
                SaveSceneTiming(i, timing, sceneClock, "Failed");
                continue;
            }
            if (!reuseStartup)
            {
                yield return SceneManager.LoadSceneAsync(i);
            }
            yield return null;
            active = SceneManager.GetActiveScene();
            timing.loadSeconds = operationClock.Elapsed.TotalSeconds;
            if (!active.isLoaded || active.buildIndex != i || !StringComparer.Ordinal.Equals(active.path, path))
            {
                File.WriteAllLines(Path.Combine(output, "scene-" + i + ".errors.txt"), new[]
                {
                    $"Expected loaded build scene {i} ({path}); observed {active.buildIndex} ({active.path})."
                });
                failed++;
                SaveSceneTiming(i, timing, sceneClock, "Failed");
                continue;
            }
            operationClock.Restart();
            LoaderReceipt loader = null;
            if (fantasyDemo != null)
            {
                loader = new LoaderReceipt { scene = path };
                yield return ObserveFantasyLoader(active, loader);
                File.WriteAllText(Path.Combine(output, "scene-" + i + ".loader.json"), JsonUtility.ToJson(loader, true));
            }
            Camera[] screenCameras = Camera.allCameras.Where(c => IsBaseGameCamera(c) && c.targetTexture == null &&
                (loader == null || (loader.ready && c.gameObject.scene.path == fantasyDemo))).ToArray();
            Camera camera = screenCameras.Contains(Camera.main) ? Camera.main : screenCameras.FirstOrDefault();
            bool expectedNoCamera = loader == null && camera == null && ExpectedNoCamera.Contains(path);
            RenderTexture originalTarget = camera != null ? camera.targetTexture : null;
            File.WriteAllText(Path.Combine(output, "scene-" + i + ".camera.json"),
                JsonUtility.ToJson(new CaptureCameraRecord
                { scene = path, camera = camera != null ? camera.name : "", cameraScene = camera != null ? camera.gameObject.scene.path : "",
                  selection = "MainScreenBaseCameraOrFirstActiveScreenBaseGameCamera", baseCameraCount = Camera.allCameras.Count(IsBaseGameCamera), screenBaseCameraCount = screenCameras.Length, expectedNoCamera = expectedNoCamera }, true));
            bool fogScene = path is "Assets/URPFog/Scenes/SampleScene.unity" or TransparentFogScene;
            var target = new RenderTexture(fogScene ? 640 : 1280, fogScene ? 360 : 720, 24, RenderTextureFormat.ARGB32);
            // 自動描画を止めるbatch Playerでも、VFX/historyを実際の描画frameで進める。
            // URPの描画要求で撮る（Camera.Renderの直接呼出しは使わない）。描画先はtargetで、Cameraの設定は変えない。
            var request = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = target };
            if (camera != null) { target.Create(); }
            if (camera != null && !UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(camera, request))
            { errors.Add("Unavailable: StandardRequest is not supported for the selected Player camera."); camera = null; }
            timing.setupSeconds = operationClock.Elapsed.TotalSeconds;
            operationClock.Restart();
            float settleUntil = Time.realtimeSinceStartup + 4;
            while (Time.realtimeSinceStartup < settleUntil)
            {
                if (camera != null) { SampleCameraCapture.Submit(camera, request); }
                yield return null;
            }
            timing.settleSeconds = operationClock.Elapsed.TotalSeconds;
            operationClock.Restart();
            if (camera != null)
            {
                try
                {
                    using var clock = SampleCaptureClock.Begin(camera);
                    string brgMode = Environment.GetEnvironmentVariable("OMNI_ACCEPT_SCENE_BRG");
                    var beforeBrg = string.IsNullOrEmpty(brgMode) ? null : BrgObservation.Read(camera);
                    bool radialCameraObserved = false, radialCameraEnabled = false;
                    if (path is FantasyVfxTestScene or FantasyOriginalVfxTestScene)
                    {
                        clock.ObservePrimaryCamera = (_, rendering) =>
                        {
                            radialCameraObserved = true;
                            radialCameraEnabled = rendering.cameraData.camera.GetComponents<Behaviour>().Any(component =>
                                component && component.isActiveAndEnabled && component.GetType().FullName == "Omni.RadialCamera");
                        };
                    }
                    if (fogScene)
                    {
                        var fog = new FogPlayerCapture
                        {
                            scene = path,
                            radialCamera = camera.GetComponents<Behaviour>().Any(component => component &&
                                component.isActiveAndEnabled && component.GetType().FullName == "Omni.RadialCamera"),
                        };
                        var stack = new List<Camera> { camera };
                        if (camera.TryGetComponent<UniversalAdditionalCameraData>(out var fogCameraData) &&
                            fogCameraData.cameraStack != null)
                            stack.AddRange(fogCameraData.cameraStack.Where(overlay => overlay && overlay.isActiveAndEnabled));
                        var savedTargets = stack.Select(item => item.targetTexture).ToArray();
                        void RecordFogCamera(ScriptableRenderContext _, Camera rendered)
                        {
                            if (stack.Contains(rendered)) fog.renderedCameras.Add(rendered.name);
                        }
                        RenderPipelineManager.beginCameraRendering += RecordFogCamera;
                        try { clock.Submit(camera, request); }
                        finally { RenderPipelineManager.beginCameraRendering -= RecordFogCamera; }
                        fog.targetsRestored = stack.Select(item => item.targetTexture).SequenceEqual(savedTargets);
                        File.WriteAllText(Path.Combine(output, "scene-" + i + ".fog.json"), JsonUtility.ToJson(fog, true));
                    }
                    else
                    {
                        clock.Submit(camera, request);
                    }
                    var capture = clock.Receipt("player", "scene-" + i + ".png", 1);
                    if (beforeBrg != null)
                    {
                        var after = BrgObservation.Read(camera);
                        File.WriteAllText(Path.Combine(output, "scene-" + i + ".brg.json"),
                            JsonUtility.ToJson(new BrgCapture { before = beforeBrg, after = after, expected = brgMode }, true));
                        bool sameView = beforeBrg.view == after.view && after.view != "0" &&
                            beforeBrg.frame == after.frame && beforeBrg.generation == after.generation;
                        bool drew = after.active && after.owned > 0 && after.packet && after.visible > 0 &&
                            after.commands > 0 && (!beforeBrg.packet || after.sequence > beforeBrg.sequence);
                        bool off = !after.active && after.owned == 0 && !after.packet;
                        if (!sameView || !(brgMode == "on" && drew || brgMode == "off" && off))
                            errors.Add("Scene BRG capture disagrees with the requested mode. See scene-" + i + ".brg.json");
                    }
                    capture.radialCameraObserved = radialCameraObserved;
                    capture.radialCameraEnabled = radialCameraEnabled;
                    File.WriteAllText(Path.Combine(output, "scene-" + i + ".clock.json"), JsonUtility.ToJson(capture, true));
                    if (loader != null)
                    {
                        var view = new LoaderCaptureView
                        {
                            camera = camera.name,
                            position = camera.transform.position,
                            rotation = camera.transform.rotation,
                            lensShift = camera.lensShift,
                            sensorSize = camera.sensorSize,
                            near = camera.nearClipPlane,
                            fieldOfView = camera.fieldOfView,
                            focalLength = camera.focalLength,
                            physical = camera.usePhysicalProperties,
                            orthographic = camera.orthographic,
                            radialCamera = camera.GetComponents<Behaviour>().Any(component => component &&
                                component.isActiveAndEnabled && component.GetType().FullName == "Omni.RadialCamera"),
                        };
                        File.WriteAllText(Path.Combine(output, "scene-" + i + ".loader-view.json"), JsonUtility.ToJson(view, true));
                    }
                }
                catch (Exception error)
                {
                    errors.Add(error.ToString());
                    camera.targetTexture = originalTarget;
                    camera = null;
                }
            }
            if (camera == null && expectedNoCamera) { /* 読込とエラー0だけを確認する */ }
            else if (camera == null) { errors.Add("No active onscreen Base Game camera was available for background Player capture; auxiliary/offscreen views do not certify Player output."); }
            else
            {
                var previous = RenderTexture.active;
                var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                pixels.Apply();
                Color32[] observed = pixels.GetPixels32();
                Color32 first = observed[0];
                if (!observed.Any(c => c.r != first.r || c.g != first.g || c.b != first.b))
                { errors.Add("Capture is spatially blank; scene rendering is unavailable for acceptance."); }
                File.WriteAllBytes(Path.Combine(output, "scene-" + i + ".png"), pixels.EncodeToPNG());
                RenderTexture.active = previous;
                Destroy(pixels);
                camera.targetTexture = originalTarget;
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OMNI_ACCEPT_SCENE_BRG")))
                {
                    try { WriteBrgRenderers(Path.Combine(output, "scene-" + i + ".brg-renderers.jsonl")); }
                    catch (Exception error) { errors.Add(error.ToString()); }
                }
                if (path == TransparentFogScene)
                {
                    try { CaptureFogOverlayControl(camera, request, target, Path.Combine(output, "scene-" + i)); }
                    catch (Exception error) { errors.Add(error.ToString()); }
                }
                if (loader?.ready == true && Environment.GetEnvironmentVariable("OMNI_ACCEPT_LOADER_MOTION_CONTROLS") == "1")
                {
                    try { CaptureFantasyLoaderMotion(camera, request, Path.Combine(output, "scene-" + i)); }
                    catch (Exception error) { errors.Add(error.ToString()); }
                }
                if ((path is FantasyVfxTestScene or FantasyOriginalVfxTestScene) &&
                    Environment.GetEnvironmentVariable("OMNI_ACCEPT_FANTASY_VFX_FLOOR_CONTROL") == "1")
                {
                    try { CaptureFantasyVfxFloorControl(active, camera, request, Path.Combine(output, "scene-" + i + "-floor")); }
                    catch (Exception error) { errors.Add(error.ToString()); }
                }
                timing.captureSeconds = operationClock.Elapsed.TotalSeconds;
            }
            string grassMode = Environment.GetEnvironmentVariable("OMNI_ACCEPT_GRASS_PLAYER");
            if (path == VfxLearningScene && camera != null)
            {
                var capture = CapturePlayerVfx(i, active, camera);
                using (capture as IDisposable)
                {
                    while (true)
                    {
                        object frame;
                        try
                        {
                            if (!capture.MoveNext()) break;
                            frame = capture.Current;
                        }
                        catch (Exception error) { errors.Add(error.ToString()); break; }
                        yield return frame;
                    }
                }
            }
            if (path == SampleWaterCapture.ScenePath && camera != null)
            {
                var material = Resources.Load<Material>("OmniAcceptanceWaterOccluder");
                if (!material) errors.Add("Missing water occluder build fixture.");
                else
                {
                    bool radial = material.shader.name.StartsWith("Omni/Radial/", StringComparison.Ordinal);
                    yield return SampleWaterCapture.Run(camera, material.shader, radial,
                        label => Path.Combine(output, "scene-" + i + "-water-" + label + ".png"),
                        error => { if (error != null) errors.Add(error.ToString()); },
                        (label, capture) => File.WriteAllText(Path.Combine(output, "scene-" + i + "-water-" + label + ".clock.json"),
                            JsonUtility.ToJson(capture, true)));
                    File.WriteAllText(Path.Combine(output, "scene-" + i + "-water.json"),
                        JsonUtility.ToJson(new WaterCameraRecord { scene = path, camera = camera.name,
                            shader = material.shader.name, shaderTimeSeconds = 1f,
                            radialCamera = camera.GetComponents<Behaviour>().Any(b => b && b.isActiveAndEnabled &&
                                b.GetType().FullName == "Omni.RadialCamera") }, true));
                }
            }
            if (camera != null && (grassMode == "1" || grassMode == "standard"))
            {
                operationClock.Restart();
                yield return CaptureGrassControls(i, path, camera, request, grassMode == "standard");
                if (Environment.GetEnvironmentVariable("OMNI_ACCEPT_GRASS_NEAR_VIEW") == "1")
                    yield return CaptureGrassControls(i, path, camera, request, grassMode == "standard", nearView: true);
                timing.grassSeconds = operationClock.Elapsed.TotalSeconds;
            }
            operationClock.Restart();
            target.Release();
            Destroy(target);
            yield return null;
            File.WriteAllLines(Path.Combine(output, "scene-" + i + ".errors.txt"), errors);
            timing.cleanupSeconds = operationClock.Elapsed.TotalSeconds;
            SaveSceneTiming(i, timing, sceneClock, errors.Count == 0 ? "Completed" : "Failed");
            Debug.Log("[SAMPLE-PLAYER] " + path + " errors=" + errors.Count);
            if (errors.Count != 0) { failed++; }
        }
        Debug.Log("[SAMPLE-PLAYER] DONE scenes=" + SceneManager.sceneCountInBuildSettings + " failed=" + failed);
        File.WriteAllText(Path.Combine(output, "completed.json"), JsonUtility.ToJson(new CompletionReceipt
        {
            failedScenes = failed,
            sceneCount = SceneManager.sceneCountInBuildSettings,
            // Editor の設定値とは別に、起動した Player で観測した値を残します。
            environment = new RuntimeEnvironment
            {
                platform = Application.platform.ToString(),
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                scriptingBackend = ScriptingBackend,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                unity = Application.unityVersion,
            },
        }, true));
        Application.Quit(failed == 0 ? 0 : 1);
    }
}

public static class SampleWaterCapture
{
    public const string ScenePath = "Assets/Samples/URP Water System/3.0.0/Water Effects Buffers/WaterEffectBuffers.unity";
    public static readonly string[] Phases = { "shown", "hidden", "restored", "objects", "objects-only", "objects-restored" };

    public static IEnumerator Run(Camera camera, Shader shader, bool radial, Func<string,string> path,
        Action<Exception> done, Action<string, SampleCaptureTiming> timing = null)
    {
        var stages = Frames(camera, shader, radial, path, timing);
        Exception failure = null;
        try
        {
            while (true)
            {
                bool more;
                try { more = stages.MoveNext(); }
                catch (Exception error) { failure = error; break; }
                if (!more) break;
                yield return stages.Current;
            }
        }
        finally { (stages as IDisposable)?.Dispose(); }
        done(failure);
    }

    static IEnumerator Frames(Camera camera, Shader shader, bool radial, Func<string,string> path,
        Action<string, SampleCaptureTiming> timing)
    {
        if (!camera || !shader || camera.targetTexture || !camera.isActiveAndEnabled)
            throw new InvalidOperationException("Water capture needs the authored active camera and occlusion shader.");
        bool active = camera.GetComponents<Behaviour>().Any(b => b && b.isActiveAndEnabled && b.GetType().FullName == "Omni.RadialCamera");
        Debug.Log($"[WATER-FRAME] camera={camera.name} expectedRadial={radial} activeRadial={active} shaderTime=1");
        if (active != radial) throw new InvalidOperationException("Water camera rendering mode does not match the switch.");
        var ocean = camera.gameObject.scene.GetRootGameObjects().Single(o => o.name == "Ocean" && o.activeInHierarchy);
        if (!ocean.GetComponents<MonoBehaviour>().Any(b => b && b.isActiveAndEnabled && b.GetType().FullName == "WaterSystem.Water"))
            throw new InvalidOperationException("Water body is unavailable.");
        var objects = new List<GameObject>();
        var materials = new List<Material>();
        var target = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGB32);
        var originalPosition = camera.transform.position;
        var originalRotation = camera.transform.rotation;
        var near = camera.nearClipPlane;
        var far = camera.farClipPlane;
        var originalProjection = camera.projectionMatrix;
        var originalCulling = camera.cullingMatrix;
        bool inverted = GL.invertCulling;
        int renderedFrames = 0, lastRenderedFrame = -1;
        void Observe(ScriptableRenderContext _, Camera rendered)
        {
            if (rendered != camera) return;
            renderedFrames++;
            lastRenderedFrame = Time.frameCount;
        }
        try
        {
            void Add(Vector3 position, Vector3 scale, Color color)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                objects.Add(go);
                go.name = "Water acceptance occluder";
                go.transform.SetPositionAndRotation(position, Quaternion.identity);
                go.transform.localScale = scale;
                var material = new Material(shader);
                materials.Add(material);
                material.SetColor("_BaseColor", color);
                go.GetComponent<Renderer>().sharedMaterial = material;
                if (radial)
                {
                    var logical = Type.GetType("Omni.Logical.Transform, Radial.Runtime", throwOnError: true);
                    logical.GetMethod("AddTo", new[] { typeof(GameObject) }).Invoke(null, new object[] { go });
                }
            }
            Add(new Vector3(-0.55f, 0.48f, -7f), new Vector3(0.60f, 1.10f, 0.35f), new Color(0.9f, 0.12f, 0.04f));
            Add(new Vector3(0.85f, -0.18f, -6.5f), new Vector3(0.62f, 0.86f, 0.48f), new Color(0.10f, 0.85f, 0.13f));
            using var clock = SampleCaptureClock.Begin(camera, 1f);
            camera.targetTexture = target;
            RenderPipelineManager.endCameraRendering += Observe;
            for (int i = 0; i < Phases.Length; i++)
            {
                foreach (var go in objects) go.SetActive(i >= 3);
                ocean.SetActive(i != 1 && i != 4);
                int first = renderedFrames;
                float deadline = Time.realtimeSinceStartup + 30f;
                while (renderedFrames - first < 4)
                {
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("Water camera did not render " + Phases[i]);
                    yield return null;
                }
                if (i == 0 || i == 3)
                {
                    var water = ocean.GetComponents<MonoBehaviour>().Single(b => b && b.GetType().FullName == "WaterSystem.Water");
                    const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
                    var material = water.GetType().GetField("_waterMaterial", fields)?.GetValue(water) as Material;
                    // 実描画は水面の表示・非表示の画像で検査する。診断から破棄済みのタイルバッファを読まない。
                    Debug.Log($"[WATER-FRAME] phase={Phases[i]} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} shader={material?.shader?.name} instancing={material?.enableInstancing} planar={Shader.IsKeywordEnabled("_REFLECTION_PLANARREFLECTION")}");
                }
                string file = path(Phases[i]);
                var capture = clock.Receipt(Phases[i], Path.GetFileName(file), 1, lastRenderedFrame);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                SamplePlayerAcceptance.WriteRenderTexturePng(target, file);
                timing?.Invoke(Phases[i], capture);
            }
        }
        finally
        {
            RenderPipelineManager.endCameraRendering -= Observe;
            ocean.SetActive(true);
            camera.targetTexture = null;
            target.Release();
            UnityEngine.Object.Destroy(target);
            foreach (var go in objects) UnityEngine.Object.Destroy(go);
            foreach (var material in materials) UnityEngine.Object.Destroy(material);
        }
        if (camera.nearClipPlane != near || camera.farClipPlane != far || camera.transform.position != originalPosition ||
            camera.transform.rotation != originalRotation || camera.projectionMatrix != originalProjection ||
            camera.cullingMatrix != originalCulling || GL.invertCulling != inverted)
            throw new InvalidOperationException("Water drawing did not restore the authored camera or reflection culling state.");
        Debug.Log($"[WATER-FRAME] restored camera={camera.name} near={near:R} far={far:R} invertCulling={inverted}");
    }
}

[Serializable]
public sealed class SampleCaptureTiming
{
    public string stage, file, camera;
    public float seconds, previousSeconds, deltaSeconds;
    public int beforeShadows, afterShadows;
    public bool radialCameraObserved, radialCameraEnabled;
}

public sealed class SampleCaptureClock : ScriptableRendererFeature, IDisposable
{
    public const float DefaultTime = 1f;
    public const float FrameDelta = 1f / 60f;
    public int BeforeShadowsExecutions { get; private set; }
    public int AfterShadowsExecutions { get; private set; }
    public Action<ScriptableRenderer, RenderingData> ObservePrimaryCamera { get; set; }

    readonly HashSet<ScriptableRendererData> renderers = new();
    readonly HashSet<Camera> captureCameras = new();
    Camera captureCamera;
    float clock;
    int beforeFrame = -1, afterFrame = -1;
    int beforeInFrame, afterInFrame;
    ClockPass beforeShadows;
    ClockPass afterShadows;
    ClockPass beforeNormals2D, beforePost2D;

    public static SampleCaptureClock Begin(Camera camera, float time = DefaultTime, Camera auxiliary = null)
    {
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline))
            throw new InvalidOperationException("Expected URP for shader clock capture");
        var feature = CreateInstance<SampleCaptureClock>();
        feature.hideFlags = HideFlags.HideAndDontSave;
        feature.captureCamera = camera;
        feature.captureCameras.Add(camera);
        if (auxiliary) feature.captureCameras.Add(auxiliary);
        if (camera.TryGetComponent<UniversalAdditionalCameraData>(out var cameraData) &&
            cameraData.renderType == CameraRenderType.Base && cameraData.cameraStack != null)
            foreach (var overlay in cameraData.cameraStack)
                if (overlay && overlay.isActiveAndEnabled)
                    feature.captureCameras.Add(overlay);
        feature.clock = time;
        try
        {
            foreach (var data in pipeline.rendererDataList)
            {
                if (!(data is UniversalRendererData || data is Renderer2DData) || !feature.renderers.Add(data))
                    continue;
                data.rendererFeatures.Add(feature);
                data.SetDirty();
            }
            if (feature.renderers.Count == 0)
                throw new InvalidOperationException("No Universal Renderer is available for shader clock capture");
            return feature;
        }
        catch
        {
            ((IDisposable)feature).Dispose();
            throw;
        }
    }

    public override void Create()
    {
        // URP は影の前と、影の描画後にカメラを再設定するときに時刻を上書きする。
        beforeShadows = new ClockPass(this, true) { renderPassEvent = RenderPassEvent.BeforeRenderingShadows };
        afterShadows = new ClockPass(this, false) { renderPassEvent = RenderPassEvent.AfterRenderingShadows };
        int firstLayer = SortingLayer.layers.OrderBy(layer => layer.value).First().id;
        beforeNormals2D = new ClockPass(this, true) { renderPassEvent2D = RenderPassEvent2D.BeforeRenderingNormals,
            renderPassSortingLayerID = firstLayer };
        beforePost2D = new ClockPass(this, false) { renderPassEvent2D = RenderPassEvent2D.BeforeRenderingPostProcessing };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
    {
        var camera = data.cameraData.camera;
        if (!captureCameras.Contains(camera))
            return;
        if (camera == captureCamera)
            ObservePrimaryCamera?.Invoke(renderer, data);
        bool universal = renderer is UniversalRenderer;
        renderer.EnqueuePass(universal ? beforeShadows : beforeNormals2D);
        renderer.EnqueuePass(universal ? afterShadows : beforePost2D);
    }

    public void Submit(Camera camera, RenderPipeline.StandardRequest request)
    {
        int before = BeforeShadowsExecutions, after = AfterShadowsExecutions;
        SampleCameraCapture.Submit(camera, request);
        if (BeforeShadowsExecutions != before + 1 || AfterShadowsExecutions != after + 1)
            throw new InvalidOperationException($"Shader clock did not execute in both passes for {camera.name}.");
    }

    public SampleCaptureTiming Receipt(string stage, string file, int submissions, int? renderedFrame = null)
    {
        int frame = renderedFrame ?? Time.frameCount;
        if (frame < 0 || beforeFrame != frame || afterFrame != frame ||
            beforeInFrame != submissions || afterInFrame != submissions)
            throw new InvalidOperationException($"Shader clock did not execute for the captured frame of {captureCamera.name}.");
        return new SampleCaptureTiming { stage = stage, file = file, camera = captureCamera.name,
            seconds = clock, previousSeconds = clock - FrameDelta, deltaSeconds = FrameDelta,
            beforeShadows = beforeInFrame, afterShadows = afterInFrame };
    }

    void IDisposable.Dispose()
    {
        foreach (var renderer in renderers)
        {
            renderer.rendererFeatures.Remove(this);
            renderer.SetDirty();
        }
        renderers.Clear();
        if (Application.isPlaying) Destroy(this);
        else DestroyImmediate(this);
    }

    sealed class ClockPass : ScriptableRenderPass2D
    {
        sealed class PassData
        {
            public SampleCaptureClock owner;
            public bool beforeShadows;
            public bool primary;
        }
        readonly SampleCaptureClock owner;
        readonly bool before;

        public ClockPass(SampleCaptureClock owner, bool before)
        {
            this.owner = owner;
            this.before = before;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            using var builder = graph.AddRasterRenderPass<PassData>("Omni diagnostic capture time", out var data);
            builder.AllowPassCulling(false);
            builder.AllowGlobalStateModification(true);
            data.owner = owner;
            data.beforeShadows = before;
            data.primary = frameData.Get<UniversalCameraData>().camera == owner.captureCamera;
            builder.SetRenderFunc(static (PassData payload, RasterGraphContext context) =>
            {
                float t = payload.owner.clock;
                const float delta = FrameDelta;
                float prev = t - delta;
                var cmd = context.cmd;
                cmd.SetGlobalVector(Shader.PropertyToID("_Time"), t * new Vector4(1f / 20f, 1f, 2f, 3f));
                cmd.SetGlobalVector(Shader.PropertyToID("_SinTime"), new Vector4(Mathf.Sin(t / 8f), Mathf.Sin(t / 4f), Mathf.Sin(t / 2f), Mathf.Sin(t)));
                cmd.SetGlobalVector(Shader.PropertyToID("_CosTime"), new Vector4(Mathf.Cos(t / 8f), Mathf.Cos(t / 4f), Mathf.Cos(t / 2f), Mathf.Cos(t)));
                cmd.SetGlobalVector(Shader.PropertyToID("unity_DeltaTime"), new Vector4(delta, 60f, delta, 60f));
                cmd.SetGlobalVector(Shader.PropertyToID("_TimeParameters"), new Vector4(t, Mathf.Sin(t), Mathf.Cos(t), 0f));
                cmd.SetGlobalVector(Shader.PropertyToID("_LastTimeParameters"), new Vector4(prev, Mathf.Sin(prev), Mathf.Cos(prev), 0f));
                if (!payload.primary) return;
                int frame = Time.frameCount;
                if (payload.beforeShadows)
                {
                    payload.owner.BeforeShadowsExecutions++;
                    payload.owner.beforeInFrame = payload.owner.beforeFrame == frame ? payload.owner.beforeInFrame + 1 : 1;
                    payload.owner.beforeFrame = frame;
                }
                else
                {
                    payload.owner.AfterShadowsExecutions++;
                    payload.owner.afterInFrame = payload.owner.afterFrame == frame ? payload.owner.afterInFrame + 1 : 1;
                    payload.owner.afterFrame = frame;
                }
            });
        }
    }
}
