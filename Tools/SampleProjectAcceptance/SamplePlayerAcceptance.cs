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

/// <summary>今回のサンプル複製でのみ使用するWindows PlayerのScene巡回と画像証跡。</summary>
public sealed class SamplePlayerAcceptance : MonoBehaviour
{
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
    { public string scene; public string camera; public string selection; public int baseCameraCount; public int screenBaseCameraCount; public bool expectedNoCamera; }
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
    }

    [Serializable] sealed class GrassCaptureState
    {
        public Vector3 position;
        public Quaternion rotation;
        public float fieldOfView, aspect, nearClip, farClip, fogDensity, fogStart, fogEnd;
        public float focalLength, orthographicSize;
        public Vector2 sensorSize, lensShift;
        public Color fogColor;
        public bool fog, physical, orthographic;
        public string fogMode, gateFit;
        public string[] lights;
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
            receipt.radialCamera = camera.GetComponents<Behaviour>().Any(component => component != null &&
                component.isActiveAndEnabled && component.GetType().FullName == "Omni.RadialCamera");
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
                RenderPipeline.SubmitRenderRequest(camera, request);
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
            receipt.captureState = new GrassCaptureState { position = camera.transform.position, rotation = camera.transform.rotation,
                fieldOfView = camera.fieldOfView, aspect = camera.aspect, nearClip = camera.nearClipPlane, farClip = camera.farClipPlane,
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
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    yield return null;
                }
                if (!Equals(wind.GetValue(currentSettings), 0f) || Shader.GetGlobalFloat(windId) != 0f)
                {
                    receipt.reason = "Grass wind changed during the fixed-wind controls.";
                    yield break;
                }
                RenderPipeline.SubmitRenderRequest(camera, request);
                WriteGrassCapture(request.destination, prefix + phase + ".png");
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

    static void WriteGrassCapture(RenderTexture target, string path)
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
            Destroy(pixels);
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
        int failed = 0;
        for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
        {
            errors.Clear();
            string path = SceneUtility.GetScenePathByBuildIndex(i);
            Scene active = SceneManager.GetActiveScene();
            // Reuse the authored startup scene when it is already the first scene to verify.
            bool reuseStartup = i == 0 && active.isLoaded && active.buildIndex == i && StringComparer.Ordinal.Equals(active.path, path);
            var timing = new PlayerSceneTiming { scene = path, reusedStartupScene = reuseStartup };
            var sceneClock = Stopwatch.StartNew();
            var operationClock = Stopwatch.StartNew();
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
            Camera[] screenCameras = Camera.allCameras.Where(c => IsBaseGameCamera(c) && c.targetTexture == null).ToArray();
            Camera camera = screenCameras.Contains(Camera.main) ? Camera.main : screenCameras.FirstOrDefault();
            bool expectedNoCamera = camera == null && ExpectedNoCamera.Contains(path);
            RenderTexture originalTarget = camera != null ? camera.targetTexture : null;
            File.WriteAllText(Path.Combine(output, "scene-" + i + ".camera.json"),
                JsonUtility.ToJson(new CaptureCameraRecord
                { scene = path, camera = camera != null ? camera.name : "",
                  selection = "MainScreenBaseCameraOrFirstActiveScreenBaseGameCamera", baseCameraCount = Camera.allCameras.Count(IsBaseGameCamera), screenBaseCameraCount = screenCameras.Length, expectedNoCamera = expectedNoCamera }, true));
            var target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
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
                if (camera != null) { UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera, request); }
                yield return null;
            }
            timing.settleSeconds = operationClock.Elapsed.TotalSeconds;
            operationClock.Restart();
            if (camera != null) { UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera, request); }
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
                timing.captureSeconds = operationClock.Elapsed.TotalSeconds;
            }
            string grassMode = Environment.GetEnvironmentVariable("OMNI_ACCEPT_GRASS_PLAYER");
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
