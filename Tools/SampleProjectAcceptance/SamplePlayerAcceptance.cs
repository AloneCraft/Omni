using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Runtime.InteropServices;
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
        string name = Environment.GetEnvironmentVariable("OMNI_ACCEPT_BGO_JOB");
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("BGO job identity is missing.");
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
        if (!inside || !desktop.StartsWith("BgoRender_", StringComparison.Ordinal) || desktop == inputName)
            throw new InvalidOperationException("Player does not belong to the expected BGO job and isolated desktop.");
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
    // EditorでGame Cameraが無いと観測したScene（Loader等）。読込とエラー0だけを確認し、画像は求めない。
    static readonly HashSet<string> ExpectedNoCamera = new HashSet<string>(
        (Environment.GetEnvironmentVariable("OMNI_ACCEPT_NO_CAMERA_SCENES") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries),
        StringComparer.Ordinal);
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
            yield return SceneManager.LoadSceneAsync(i);
            yield return null;
            Camera[] screenCameras = Camera.allCameras.Where(c => IsBaseGameCamera(c) && c.targetTexture == null).ToArray();
            Camera camera = screenCameras.Contains(Camera.main) ? Camera.main : screenCameras.FirstOrDefault();
            bool expectedNoCamera = camera == null && ExpectedNoCamera.Contains(SceneUtility.GetScenePathByBuildIndex(i));
            RenderTexture originalTarget = camera != null ? camera.targetTexture : null;
            File.WriteAllText(Path.Combine(output, "scene-" + i + ".camera.json"),
                JsonUtility.ToJson(new CaptureCameraRecord
                { scene = SceneUtility.GetScenePathByBuildIndex(i), camera = camera != null ? camera.name : "",
                  selection = "MainScreenBaseCameraOrFirstActiveScreenBaseGameCamera", baseCameraCount = Camera.allCameras.Count(IsBaseGameCamera), screenBaseCameraCount = screenCameras.Length, expectedNoCamera = expectedNoCamera }, true));
            var target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            // 自動描画を止めるbatch Playerでも、VFX/historyを実際の描画frameで進める。
            // URPの描画要求で撮る（Camera.Renderの直接呼出しは使わない）。描画先はtargetで、Cameraの設定は変えない。
            var request = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = target };
            if (camera != null) { target.Create(); }
            if (camera != null && !UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(camera, request))
            { errors.Add("Unavailable: StandardRequest is not supported for the selected Player camera."); camera = null; }
            float settleUntil = Time.realtimeSinceStartup + 4;
            while (Time.realtimeSinceStartup < settleUntil)
            {
                if (camera != null) { UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera, request); }
                yield return null;
            }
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
            }
            target.Release();
            Destroy(target);
            yield return null;
            string path = SceneUtility.GetScenePathByBuildIndex(i);
            File.WriteAllLines(Path.Combine(output, "scene-" + i + ".errors.txt"), errors);
            Debug.Log("[SAMPLE-PLAYER] " + path + " errors=" + errors.Count);
            if (errors.Count != 0) { failed++; }
        }
        Debug.Log("[SAMPLE-PLAYER] DONE scenes=" + SceneManager.sceneCountInBuildSettings + " failed=" + failed);
        File.WriteAllText(Path.Combine(output, "completed.json"), "{\"failedScenes\":" + failed
            + ",\"sceneCount\":" + SceneManager.sceneCountInBuildSettings + "}");
        Application.Quit(failed == 0 ? 0 : 1);
    }
}
