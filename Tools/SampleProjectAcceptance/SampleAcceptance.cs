using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Stopwatch = System.Diagnostics.Stopwatch;
using Win32Exception = System.ComponentModel.Win32Exception;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>SampleProjectsの複製だけで使用する導入・変換検証。製品アセンブリへ静的依存しない。</summary>
public static class SampleAcceptance
{
    [Serializable] public class Report
    {
        public string step;
        public string unity;
        public string packageRoot;
        public string packageVersion;
        public string urp;
        public string urpPath;
        public string pipeline;
        public string activeConverterProfile;
        public string activeConverterMvid;
        public bool isolatedConverter;
        public bool converterDeploymentCommitted;
        public List<SceneRecord> scenes = new List<SceneRecord>();
        public List<string> errors = new List<string>();
    }

    [Serializable] public class EditorSceneTiming
    {
        public string startedAt = DateTimeOffset.UtcNow.ToString("O");
        public string endedAt;
        public string status;
        public double totalSeconds;
        public double openSeconds = -1;
        public double switchSeconds = -1;
        public double saveSeconds = -1;
        public double inspectSeconds = -1;
    }

    [Serializable] public class SceneRecord
    {
        public string path;
        public string scenePipeline;
        public string exclusion;
        public EditorSceneTiming timing;
        public string exception;
        public bool switchSucceeded;
        public string outcome;
        public string reason;
        public int conversionErrors;
        public int missingScripts;
        public int renderers;
        public int activeRenderers;
        public int cameras;
        public int radialCameras;
        public int enabledRadialCameras;
        public int nullMaterials;
        public int terrains;
        public List<string> shaderErrors = new List<string>();
        public List<string> materials = new List<string>();
        public List<string> materialBindings = new List<string>();
        public int materialBindingsWithoutPersistentId;
        public string largeWorldSceneSha256;
        public List<string> captures = new List<string>();
        public List<string> captureNotes = new List<string>();
        public List<string> rendererState = new List<string>();
        public List<string> featureState = new List<string>();
        // 変換エラーのうち、名称・タグから対象外候補として挙げたもの。合意済みの除外ではない。
        public List<string> outOfScopeConversionErrors = new List<string>();
    }

    /// <summary>
    /// 診断表示になったMaterialの元Shaderについて、対象外かもしれない候補を数えます。製品のメッセージ文ではなく、
    /// 元Shaderの名前とファイル内容（URPの<c>UniversalPipeline</c> Tagの有無）で判定します。
    /// </summary>
    static int CountOutOfScopeConversionErrors(SceneRecord record)
    {
        object entries = Find("Omni.Editor.Manager.OmniMaterialScanner").GetMethod("ScanUsedInActiveScene").Invoke(null, null);
        int count = 0;
        foreach (object entry in (System.Collections.IEnumerable)entries)
        {
            if (Get(entry, "ShaderUsage")?.ToString() != "DiagnosticRadial") { continue; }
            string shaderName = Get(entry, "ShaderName") as string ?? string.Empty;
            string shaderPath = Get(entry, "SourceShaderPath") as string ?? string.Empty;
            string kind = null;
            if (shaderName.StartsWith("Hidden/", StringComparison.Ordinal)) { kind = "HiddenUtilityShader"; }
            else if (shaderPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) && File.Exists(shaderPath) &&
                     !File.ReadAllText(shaderPath).Contains("UniversalPipeline")) { kind = "BuiltInRenderPipelineOnlyShader"; }
            if (kind == null) { continue; }
            record.outOfScopeConversionErrors.Add(kind + ": " + shaderName + " (" + shaderPath + ")");
            count++;
        }
        return count;
    }

    static string Arg(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
    static string Output => Arg("-acceptanceOutput") ?? "AcceptanceResults";
    static string Step => Arg("-acceptanceStep") ?? "unknown";
    static Type Find(string name) => UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
        .Select(a => a.GetType(name)).FirstOrDefault(t => t != null);
    static T Value<T>(object result, string name) => (T)result.GetType().GetProperty(name).GetValue(result);

    [Serializable] private sealed class IsolationReceipt
    {
        public int pid;
        public long processStartFileTimeUtc;
        public uint threadId;
        public string jobName;
        public string threadDesktop;
        public string inputDesktop;
        public bool inExpectedJob;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenJobObject(uint access, bool inherit, string name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool inside);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserObjectInformationW(IntPtr handle, int index, StringBuilder value, uint length, out uint required);

    private static string DesktopName(IntPtr handle)
    {
        if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        var value = new StringBuilder(512);
        if (!GetUserObjectInformationW(handle, 2, value, (uint)(value.Capacity * 2), out _))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return value.ToString();
    }

    /// <summary>正式受入では、この Unity が指定 Job と入力外 desktop にいることを照合する。</summary>
    public static void AssertAcceptanceIsolation()
    {
        if (Environment.GetEnvironmentVariable("OMNI_ACCEPT_ISOLATION_REQUIRED") != "1") return;
        try { CheckAcceptanceIsolation(); }
        catch (Exception error)
        {
            Directory.CreateDirectory(Output);
            File.WriteAllText(Path.Combine(Output, Step + "-isolation-error.txt"), error.ToString());
            throw;
        }
    }

    private static void CheckAcceptanceIsolation()
    {
        string directDesktop = Environment.GetEnvironmentVariable("OMNI_ACCEPT_DIRECT_DESKTOP");
        string name = string.IsNullOrEmpty(directDesktop)
            ? Environment.GetEnvironmentVariable("OMNI_ACCEPT_BGO_JOB")
            : Environment.GetEnvironmentVariable("OMNI_ACCEPT_DIRECT_JOB");
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Acceptance job identity is missing.");
        IntPtr job = OpenJobObject(4, false, name);
        if (job == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        bool inside;
        try
        {
            if (!IsProcessInJob(GetCurrentProcess(), job, out inside)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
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
        File.WriteAllText(Path.Combine(Output, Step + "-isolation.json"), JsonUtility.ToJson(receipt, true));
        bool expectedDesktop = string.IsNullOrEmpty(directDesktop)
            ? desktop.StartsWith("BgoRender_", StringComparison.Ordinal)
            : string.Equals(desktop, directDesktop, StringComparison.Ordinal);
        if (!inside || !expectedDesktop || desktop == inputName)
            throw new InvalidOperationException("Unity does not belong to the expected acceptance job and isolated desktop.");
    }

    /// <summary>パッケージ導入前の原本を同一Unity環境で観測する。</summary>
    public static void Baseline() { Run(null); }
    /// <summary>パッケージ導入に伴う自動変更を観測する。</summary>
    public static void Installed() { Run(null); }
    /// <summary>Managerと同じ製品の統合切替入口で対数表示へ変換する。</summary>
    public static void Convert() { Run("Logarithmic"); }
    /// <summary>ManagerのProject-wide範囲でFeature参照を含む書換可能なMaterialを変換する。</summary>
    public static void ProjectConvert() { Run("ProjectLogarithmic"); }
    /// <summary>Project-wideのMaterialとロード済みCameraを標準へ戻す。</summary>
    public static void ProjectRestore() { Run("ProjectStandard"); }
    /// <summary>製品契約どおり標準表示へ戻す。追加Cameraの削除は要求しない。</summary>
    public static void Restore() { Run("Standard"); }
    /// <summary>現在の保存状態の描画・Renderer Featureの接続を変更せず観測する。</summary>
    public static void Probe() { Run(null); }

    static object Get(object instance, string name)
    {
        if (instance == null) { return null; }
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        Type type = instance.GetType();
        FieldInfo field = type.GetField(name, flags);
        return field != null ? field.GetValue(instance) : type.GetProperty(name, flags)?.GetValue(instance);
    }
    static object Call(object instance, string name, params object[] arguments)
    {
        return instance.GetType().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(m => m.Name == name && m.GetParameters().Length == arguments.Length).Invoke(instance, arguments);
    }
    /// <summary>Shadersタブと同じ入口で依頼を確定し、許可されたファイルとプロンプトを証跡へ保存する。</summary>
    public static void AiPrepare()
    {
        Directory.CreateDirectory(Output);
        try
        {
            string source = Arg("-aiShader") ?? throw new InvalidOperationException("-aiShader is required");
            Type type = Find("Omni.Editor.Manager.AiConversion.OmniAiConversionCoordinator");
            object coordinator = type.GetProperty("Shared", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            Call(coordinator, "Refresh", new List<string> { source });
            object request = Call(coordinator, "PrepareRequest", source, "agent", false);
            if (!(bool)Get(request, "Success")) { throw new InvalidOperationException((string)Get(request, "Error")); }
            object prompt = Get(request, "Prompt");
            File.WriteAllText(Path.Combine(Output, "ai.prompt.md"), (string)Get(prompt, "Text"));
            File.WriteAllLines(Path.Combine(Output, "ai.included.txt"),
                ((System.Collections.IEnumerable)Get(prompt, "IncludedFiles")).Cast<object>().Select(o => o.ToString()));
            object committed = Call(coordinator, "CommitRequest", request);
            bool ok = (bool)(Get(committed, "Ok") ?? Get(committed, "Success"));
            File.WriteAllText(Path.Combine(Output, Step + ".json"), JsonUtility.ToJson(new AiRecord
            { source = source, attempt = (int)Get(request, "Attempt"), success = ok,
              message = (string)Get(committed, "Message") }, true));
            EditorApplication.Exit(ok ? 0 : 1);
        }
        catch (Exception error)
        { File.WriteAllText(Path.Combine(Output, Step + ".error.txt"), error.ToString()); EditorApplication.Exit(1); }
    }
    /// <summary>確定依頼のresult.jsonを取り込み、全機械判定を再実行する。確認済みフラグは操作しない。</summary>
    public static void AiIngest()
    {
        Directory.CreateDirectory(Output);
        try
        {
            string source = Arg("-aiShader") ?? throw new InvalidOperationException("-aiShader is required");
            Type type = Find("Omni.Editor.Manager.AiConversion.OmniAiConversionCoordinator");
            object coordinator = type.GetProperty("Shared", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            Call(coordinator, "Refresh", new List<string> { source });
            object ingested = Call(coordinator, "IngestResult", source, null);
            bool ok = (bool)(Get(ingested, "Ok") ?? Get(ingested, "Success"));
            object judgement = Call(coordinator, "RunJudgeNow", source, false, false, null);
            bool judged = (bool)(Get(judgement, "Ok") ?? Get(judgement, "Success"));
            object view = Call(coordinator, "TryGetView", source);
            object report = Get(view, "Report");
            bool passed = report != null && (bool)Get(report, "passed");
            File.WriteAllText(Path.Combine(Output, Step + ".json"), JsonUtility.ToJson(new AiRecord
            { source = source, success = ok && judged && passed, status = Get(view, "Status")?.ToString(),
              message = (string)Get(ingested, "Message"), firstFailure = (string)Get(view, "FirstFailure") }, true));
            EditorApplication.Exit(ok && judged && passed ? 0 : 1);
        }
        catch (Exception error)
        { File.WriteAllText(Path.Combine(Output, Step + ".error.txt"), error.ToString()); EditorApplication.Exit(1); }
    }
    [Serializable] public class AiRecord
    { public string source; public int attempt; public bool success; public string message; public string status; public string firstFailure; }

    internal static void EnsurePipeline()
    {
        string caseFile = Path.Combine(Application.dataPath, "OmniAcceptance/case-configuration.json");
        if (File.Exists(caseFile))
        {
            var declaration = JsonUtility.FromJson<AcceptanceCaseConfiguration>(File.ReadAllText(caseFile));
            var selectedCase = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(declaration.pipeline);
            if (selectedCase == null)
                throw new InvalidOperationException("Declared acceptance pipeline is unavailable: " + declaration.pipeline);
            GraphicsSettings.defaultRenderPipeline = selectedCase;
            int originalQuality = QualitySettings.GetQualityLevel();
            for (int index = 0; index < QualitySettings.names.Length; index++)
            {
                QualitySettings.SetQualityLevel(index, false);
                QualitySettings.renderPipeline = selectedCase;
            }
            QualitySettings.SetQualityLevel(originalQuality, false);
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory(Output);
            File.WriteAllText(Path.Combine(Output, Step + "-pipeline-normalization.json"),
                JsonUtility.ToJson(new PipelineNormalizationRecord
                { action = "UseExplicitAcceptanceCasePipeline", pipeline = declaration.pipeline,
                  quality = QualitySettings.names[originalQuality] }, true));
            return;
        }
        // 選択中QualityにだけURPが設定されているサンプルでは、nullの他QualityがBuilt-inへ落ちる。
        // URP統一の検証では同じ既存Assetを既定にも使う。明示済みのQuality別Assetは保持する。
        if (GraphicsSettings.defaultRenderPipeline == null && QualitySettings.renderPipeline is UniversalRenderPipelineAsset selected)
        {
            GraphicsSettings.defaultRenderPipeline = selected;
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory(Output);
            File.WriteAllText(Path.Combine(Output, Step + "-pipeline-normalization.json"),
                JsonUtility.ToJson(new PipelineNormalizationRecord
                { action = "UseSelectedQualityUrpAsGraphicsDefault", pipeline = AssetDatabase.GetAssetPath(selected),
                  quality = QualitySettings.names[QualitySettings.GetQualityLevel()] }, true));
        }
        if (GraphicsSettings.defaultRenderPipeline != null || QualitySettings.renderPipeline != null) { return; }
        string[] ids = AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset", new[] { "Assets" });
        var candidates = ids.Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToArray();
        UniversalRenderPipelineAsset pipeline = candidates.Length > 0
            ? AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(candidates[0]) : null;
        if (pipeline == null)
        {
            // 専用設定を持たないサンプルに限り基準と変換先の両方で同じ既定を使用する。
            if (!AssetDatabase.IsValidFolder("Assets/OmniAcceptance/Generated"))
            { AssetDatabase.CreateFolder("Assets/OmniAcceptance", "Generated"); }
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(renderer, "Assets/OmniAcceptance/Generated/ForwardRenderer.asset");
            pipeline = UniversalRenderPipelineAsset.Create(renderer);
            pipeline.supportsCameraDepthTexture = true;
            pipeline.supportsCameraOpaqueTexture = true;
            AssetDatabase.CreateAsset(pipeline, "Assets/OmniAcceptance/Generated/Pipeline.asset");
        }
        GraphicsSettings.defaultRenderPipeline = pipeline;
        int current = QualitySettings.GetQualityLevel();
        for (int i = 0; i < QualitySettings.names.Length; i++)
        { QualitySettings.SetQualityLevel(i, false); QualitySettings.renderPipeline = pipeline; }
        QualitySettings.SetQualityLevel(current, false);
        AssetDatabase.SaveAssets();
    }

    [Serializable] public class AcceptanceCaseConfiguration
    { public string sourceCase; public string pipeline; public string reason; }

    [Serializable] public class PipelineNormalizationRecord
    { public string action; public string pipeline; public string quality; }

    static string Exclusion(string path)
    {
        if (path.StartsWith("Assets/OmniAcceptance/", StringComparison.Ordinal)
            || path.StartsWith("Assets/BuildTools/", StringComparison.Ordinal)
            || path.StartsWith("Assets/Radial/", StringComparison.Ordinal)) { return "verification/generated asset"; }
        // 名前だけでは適用外と断定できない。製品外と合意されるまでは受入対象として調べる。
        return null;
    }

    static void ConfirmPinnedConverter(Report report)
    {
        string[] arguments = Environment.GetCommandLineArgs();
        int option = Array.IndexOf(arguments, "-acceptanceConverterProfile");
        if (option < 0) return;
        if (option + 1 >= arguments.Length) throw new InvalidOperationException("Missing -acceptanceConverterProfile value.");
        var probe = typeof(SampleAcceptance).Assembly.GetType("RepresentativeAcceptance", throwOnError: true)
            .GetMethod("ConfirmSampleConverter", BindingFlags.Static | BindingFlags.Public);
        string profile = arguments[option + 1];
        report.activeConverterMvid = (string)probe.Invoke(null, new object[] { profile });
        report.activeConverterProfile = profile;
        report.isolatedConverter = true;
        report.converterDeploymentCommitted = true;
    }

    static void Run(string mode)
    {
        Directory.CreateDirectory(Output);
        var report = new Report { step = Step, unity = Application.unityVersion };
        var urp = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(
            "Packages/com.unity.render-pipelines.universal/package.json");
        report.urp = urp?.version;
        report.urpPath = urp?.resolvedPath;
        Application.LogCallback callback = (message, stack, type) =>
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            { report.errors.Add(message + "\n" + stack); }
            // 植生の一部だけを準備して残りを外した場合も、黙った欠落として失敗にする。
            else if (type == LogType.Warning && message.StartsWith(VegetationPartialWarning, StringComparison.Ordinal))
            { report.errors.Add(message + "\n" + stack); }
        };
        Application.logMessageReceived += callback;
        try
        {
            AssertAcceptanceIsolation();
            ConfirmPinnedConverter(report);
        }
        catch (Exception error)
        {
            report.errors.Add(error.ToString());
            Application.logMessageReceived -= callback;
            Save(report);
            EditorApplication.Exit(1);
            return;
        }
        int failed = 0;
        RenderPipelineAsset previousQualityPipeline = QualitySettings.renderPipeline;
        try
        {
            EnsurePipeline();
            previousQualityPipeline = QualitySettings.renderPipeline;
            var pipeline = QualitySettings.renderPipeline ?? GraphicsSettings.defaultRenderPipeline;
            report.pipeline = AssetDatabase.GetAssetPath(pipeline);
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.omni.rendering/package.json");
            report.packageRoot = info == null ? null : info.resolvedPath;
            report.packageVersion = info == null ? null : info.version;
            var switchType = Find("Omni.Editor.Manager.RadialRenderingSwitch");
            if ((mode != null || Step == "installed") && switchType == null)
            { throw new InvalidOperationException("Distributed Omni assembly is unavailable"); }
            string[] paths = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToArray();
            if (paths.Length == 0) { throw new InvalidOperationException("No sample scenes were discovered"); }
            foreach (string path in paths)
            {
                var record = new SceneRecord { path = path, exclusion = Exclusion(path) };
                report.scenes.Add(record);
                if (record.exclusion != null) { continue; }
                record.timing = new EditorSceneTiming();
                var sceneClock = Stopwatch.StartNew();
                var operationClock = Stopwatch.StartNew();
                int failuresBeforeScene = failed;
                try
                {
                    var scenePipeline = ResolveSceneQualityPipeline(path, previousQualityPipeline);
                    if (QualitySettings.renderPipeline != scenePipeline) QualitySettings.renderPipeline = scenePipeline;
                    record.scenePipeline = AssetDatabase.GetAssetPath(scenePipeline ?? GraphicsSettings.defaultRenderPipeline);
                    Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    record.timing.openSeconds = operationClock.Elapsed.TotalSeconds;
                    if (mode != null)
                    {
                        operationClock.Restart();
                        string modeName = mode.StartsWith("Project", StringComparison.Ordinal) ? mode.Substring(7) : mode;
                        Type modeType = switchType.GetNestedType("RenderingMode");
                        object enumValue = Enum.Parse(modeType, modeName);
                        object result;
                        if (mode.StartsWith("Project", StringComparison.Ordinal))
                        {
                            object scan = Find("Omni.Editor.Manager.OmniMaterialScanner")
                                .GetMethod("ScanWritableProjectAssets").Invoke(null, null);
                            var materials = ((System.Collections.IEnumerable)Get(scan, "Entries")).Cast<object>()
                                .Where(e => modeName == "Standard" || !(bool)Get(e, "IsExcluded"))
                                .Select(e => Get(e, "SourceMaterial") as Material).Where(m => m != null).ToArray();
                            result = switchType.GetMethod("TrySwitchProjectMaterials").Invoke(null, new object[] { enumValue, materials });
                            if (Value<bool>(result, "Succeeded"))
                            { switchType.GetMethod("TrySwitchLoadedSceneCameras").Invoke(null, new[] { enumValue }); }
                        }
                        else
                        { result = switchType.GetMethod("TrySwitch", new[] { modeType }).Invoke(null, new[] { enumValue }); }
                        record.switchSucceeded = Value<bool>(result, "Succeeded");
                        record.outcome = result.GetType().GetProperty("Outcome").GetValue(result).ToString();
                        record.reason = Value<string>(result, "Reason");
                        record.conversionErrors = Value<int>(result, "ConversionErrorCount");
                        // 名前やタグだけでは対象外を確定できない。参考情報は残しつつ、変換エラーは未合意のまま合格させない。
                        if (record.outcome == "CompletedWithConversionErrors" && record.conversionErrors > 0)
                        { CountOutOfScopeConversionErrors(record); }
                        bool onlyOutOfScope = false;
                        record.timing.switchSeconds = operationClock.Elapsed.TotalSeconds;
                        operationClock.Restart();
                        if ((!record.switchSucceeded || record.conversionErrors != 0) && !onlyOutOfScope) { failed++; }
                        EditorSceneManager.SaveScene(scene);
                        record.timing.saveSeconds = operationClock.Elapsed.TotalSeconds;
                    }
                    operationClock.Restart();
                    Inspect(scene, record);
                    if (path == WaterScene) CaptureWaterControls(scene);
                    if (path == ShadingRateLodScene) CaptureLodControls(scene);
                    InspectRuntimeState(scene, record);
                    record.timing.inspectSeconds = operationClock.Elapsed.TotalSeconds;
                    if (record.missingScripts > 0 || record.shaderErrors.Count > 0) { failed++; }
                    if (mode == "Standard" && record.enabledRadialCameras != 0) { failed++; }
                }
                catch (Exception ex)
                {
                    record.exception = (ex.InnerException ?? ex).ToString();
                    failed++;
                }
                record.timing.totalSeconds = sceneClock.Elapsed.TotalSeconds;
                record.timing.endedAt = DateTimeOffset.UtcNow.ToString("O");
                record.timing.status = failed == failuresBeforeScene ? "Completed" : "Failed";
                Save(report);
                Debug.Log("[SAMPLE] " + Step + " " + path + " outcome=" + record.outcome
                    + " missing=" + record.missingScripts + " shaderErrors=" + record.shaderErrors.Count);
            }
            AssetDatabase.SaveAssets();
        }
        catch (Exception ex) { report.errors.Add(ex.ToString()); failed++; }
        finally
        {
            if (QualitySettings.renderPipeline != previousQualityPipeline) QualitySettings.renderPipeline = previousQualityPipeline;
            Application.logMessageReceived -= callback;
            Save(report);
        }
        Debug.Log("[SAMPLE] DONE step=" + Step + " scenes=" + report.scenes.Count + " failures=" + failed);
        // Baseline defects remain data, not a reason to suppress subsequent Omni diagnosis.
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }

    static RenderPipelineAsset ResolveSceneQualityPipeline(string scenePath, RenderPipelineAsset fallback)
    {
        const string prefix = "Assets/Samples/Universal RP/";
        const string packageSamples = "/URP Package Samples/";
        if (!scenePath.StartsWith(prefix, StringComparison.Ordinal)) return fallback;
        int rootEnd = scenePath.IndexOf(packageSamples, prefix.Length, StringComparison.Ordinal);
        if (rootEnd < 0) return fallback;
        string assetPath = scenePath.Substring(0, rootEnd + packageSamples.Length) +
            "SharedAssets/Settings/PackageSamplesURPAsset.asset";
        var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
        if (asset == null) throw new InvalidOperationException("Missing the required URP sample pipeline: " + assetPath);
        return asset;
    }

    static void Save(Report report)
    { File.WriteAllText(Path.Combine(Output, Step + ".json"), JsonUtility.ToJson(report, true)); }

    const string WaterScene = "Assets/Samples/URP Water System/3.0.0/Water Effects Buffers/WaterEffectBuffers.unity";
    const string ShipSetupScene = "Assets/Scenes/Cockpit/Scenes/ShipSetup.unity";
    const string ShadingRateLodScene = "Assets/ThirdParty/ShadingRateDemo/Scenes/LOD.unity";
    const string GrassScene = "Assets/GrassInstancer/Scenes/SampleScene.unity";
    const string GrassSession = "Omni.SampleAcceptance.GrassLifecycle";
    static readonly string[] GrassPhases = { "convert", "repeat", "restore", "reenter" };

    public static void GrassLifecycle()
    {
        try
        {
            AssertAcceptanceIsolation();
            EnsurePipeline();
            var scenes = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath).ToArray();
            if (scenes.Length != 1 || scenes[0] != GrassScene)
                throw new InvalidOperationException("Grass lifecycle requires the verified single-Scene sample.");
            var timing = new EditorSceneTiming();
            var clock = Stopwatch.StartNew();
            EditorSceneManager.OpenScene(GrassScene, OpenSceneMode.Single);
            timing.totalSeconds = timing.openSeconds = clock.Elapsed.TotalSeconds;
            timing.endedAt = DateTimeOffset.UtcNow.ToString("O");
            timing.status = "Completed";
            var evidence = new Report { step = "grass-open-scene", unity = Application.unityVersion };
            evidence.scenes.Add(new SceneRecord { path = GrassScene, timing = timing });
            File.WriteAllText(Path.Combine(Output, "grass-open-scene.json"), JsonUtility.ToJson(evidence, true));
            SessionState.SetInt(GrassSession, 0);
            ResumeGrassLifecycle();
        }
        catch (Exception error) { FinishGrassLifecycle(error); }
    }

    [InitializeOnLoadMethod]
    static void ResumeGrassLifecycle()
    {
        if (Step != "grass-lifecycle" || SessionState.GetInt(GrassSession, -1) < 0) return;
        EditorApplication.update -= AdvanceGrassLifecycle;
        EditorApplication.update += AdvanceGrassLifecycle;
    }

    static void AdvanceGrassLifecycle()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        EditorApplication.update -= AdvanceGrassLifecycle;
        int index = SessionState.GetInt(GrassSession, -1);
        if (index < 0 || index >= GrassPhases.Length)
        {
            FinishGrassLifecycle(new InvalidOperationException("Grass lifecycle stage is unavailable."));
            return;
        }
        string phase = GrassPhases[index];
        var report = new Report { step = phase, unity = Application.unityVersion };
        var record = new SceneRecord { path = GrassScene, timing = new EditorSceneTiming() };
        var sceneClock = Stopwatch.StartNew();
        report.scenes.Add(record);
        Application.LogCallback callback = (message, stack, type) =>
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert ||
                (type == LogType.Warning && message.StartsWith(VegetationPartialWarning, StringComparison.Ordinal)))
                report.errors.Add(message + "\n" + stack);
        };
        Application.logMessageReceived += callback;
        try
        {
            ConfirmPinnedConverter(report);
            var scene = SceneManager.GetActiveScene();
            if (!scene.isLoaded || scene.path != GrassScene)
                throw new InvalidOperationException("Grass lifecycle lost its loaded Scene across compilation.");
            var operation = Find("Omni.Editor.Manager.NativeDraw.Grass.GrassManagerOperation");
            var scopeType = Find("Omni.Editor.Manager.MaterialScanScope");
            var method = operation?.GetMethod("SwitchRendering", BindingFlags.Static | BindingFlags.NonPublic);
            if (method == null || scopeType == null)
                throw new InvalidOperationException("Shared Grass Manager switch entry is unavailable.");
            var operationClock = Stopwatch.StartNew();
            string result = method.Invoke(null, new[] { (object)(phase != "restore"), Enum.Parse(scopeType, "LoadedScenes") }).ToString();
            // The product has persisted the import request. Only domain reload resumes this stage.
            if (result == "AwaitingCompilation" && (phase == "convert" || phase == "reenter")) return;
            record.timing.switchSeconds = operationClock.Elapsed.TotalSeconds;
            string expected = phase == "restore" ? "Restored" : "Applied";
            record.switchSucceeded = result == expected;
            record.outcome = result;
            if (!record.switchSucceeded) throw new InvalidOperationException("Grass Manager switch returned " + result);

            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.omni.rendering/package.json");
            var urp = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.unity.render-pipelines.universal/package.json");
            report.packageRoot = package?.resolvedPath;
            report.packageVersion = package?.version;
            report.urp = urp?.version;
            report.urpPath = urp?.resolvedPath;
            report.pipeline = AssetDatabase.GetAssetPath(QualitySettings.renderPipeline ?? GraphicsSettings.defaultRenderPipeline);
            record.scenePipeline = report.pipeline;
            operationClock.Restart();
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Grass Scene could not be saved.");
            AssetDatabase.SaveAssets();
            record.timing.saveSeconds = operationClock.Elapsed.TotalSeconds;
            operationClock.Restart();
            RecordGrassBinding(phase);
            Inspect(scene, record, phase);
            InspectRuntimeState(scene, record);
            record.timing.inspectSeconds = operationClock.Elapsed.TotalSeconds;
            if (report.errors.Count != 0 || record.missingScripts != 0 || record.shaderErrors.Count != 0 ||
                (phase == "restore" && record.enabledRadialCameras != 0))
                throw new InvalidOperationException("Grass lifecycle observations failed at " + phase);
            record.timing.totalSeconds = sceneClock.Elapsed.TotalSeconds;
            record.timing.endedAt = DateTimeOffset.UtcNow.ToString("O");
            record.timing.status = "Completed";
            File.WriteAllText(Path.Combine(Output, phase + ".json"), JsonUtility.ToJson(report, true));
            if (phase == "restore" && Arg("-acceptanceGrassStandardSnapshot") == "1")
                SnapshotGrassStandardProject();
            if (index == GrassPhases.Length - 1) { FinishGrassLifecycle(null); return; }
            SessionState.SetInt(GrassSession, index + 1);
            if (phase == "restore") EditorUtility.RequestScriptReload();
            else ResumeGrassLifecycle();
        }
        catch (Exception error)
        {
            record.exception = (error.InnerException ?? error).ToString();
            record.timing.totalSeconds = sceneClock.Elapsed.TotalSeconds;
            record.timing.endedAt = DateTimeOffset.UtcNow.ToString("O");
            record.timing.status = "Failed";
            File.WriteAllText(Path.Combine(Output, phase + ".json"), JsonUtility.ToJson(report, true));
            FinishGrassLifecycle(error);
        }
        finally { Application.logMessageReceived -= callback; }
    }

    static void SnapshotGrassStandardProject()
    {
        var project = new DirectoryInfo(Application.dataPath).Parent;
        string snapshot = project.FullName + "-standard";
        if (Path.DirectorySeparatorChar == '\\')
        {
            snapshot = WindowsExtendedPath(snapshot);
        }
        if (Directory.Exists(snapshot) || File.Exists(snapshot))
            throw new IOException("Grass standard snapshot already exists: " + snapshot);
        foreach (string input in new[] { "Assets", "Packages", "ProjectSettings" })
        {
            string source = Path.Combine(project.FullName, input);
            if (Path.DirectorySeparatorChar == '\\') source = WindowsExtendedPath(source);
            CopyGrassProjectInputs(source, Path.Combine(snapshot, input));
        }
    }

    static string WindowsExtendedPath(string path) => path.StartsWith(@"\\", StringComparison.Ordinal)
        ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;

    static void CopyGrassProjectInputs(string source, string destination)
    {
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Grass snapshot cannot follow a reparse point: " + source);
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Grass snapshot cannot follow a reparse point: " + file);
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }
        foreach (string child in Directory.EnumerateDirectories(source))
        {
            CopyGrassProjectInputs(child, Path.Combine(destination, Path.GetFileName(child)));
        }
    }

    [Serializable] class GrassBindingReceipt
    {
        public string settingsMaterialGuid, grassInstanceGuid, standardShaderGuid, generatedShaderGuid,
            activeMaterialPath, activeShaderGuid;
    }

    static void RecordGrassBinding(string phase)
    {
        const string source = "Assets/GrassInstancer/";
        var settings = AssetDatabase.LoadMainAssetAtPath(source + "Scripts/Far sparse grass.asset");
        if (settings == null) throw new InvalidOperationException("Grass Settings asset is unavailable.");
        using var serialized = new SerializedObject(settings);
        var material = serialized.FindProperty("Material")?.objectReferenceValue as Material;
        if (material == null || material.shader == null) throw new InvalidOperationException("Grass Settings material or shader is unavailable.");
        string path = AssetDatabase.GetAssetPath(material);
        var binding = new GrassBindingReceipt
        {
            settingsMaterialGuid = AssetDatabase.AssetPathToGUID(path),
            grassInstanceGuid = AssetDatabase.AssetPathToGUID(source + "Materials/GrassInstance.mat"),
            standardShaderGuid = AssetDatabase.AssetPathToGUID(source + "Shaders/GrassBillboardIndirect.shader"),
            generatedShaderGuid = AssetDatabase.AssetPathToGUID("Assets/Radial/GrassIndirect/GrassBillboardIndirect.shader"),
            activeMaterialPath = path,
            activeShaderGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(material.shader)),
        };
        File.WriteAllText(Path.Combine(Output, phase + ".grass-material.json"), JsonUtility.ToJson(binding, true));
    }

    static void FinishGrassLifecycle(Exception error)
    {
        SessionState.EraseInt(GrassSession);
        EditorApplication.update -= AdvanceGrassLifecycle;
        if (error != null) Debug.LogException(error.InnerException ?? error);
        EditorApplication.Exit(error == null ? 0 : 1);
    }

    static void InspectRuntimeState(Scene scene, SceneRecord record)
    {
        foreach (var renderer in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Renderer>(true)))
        {
            record.rendererState.Add(renderer.name + "|enabled=" + renderer.enabled + "|forceRenderingOff="
                + renderer.forceRenderingOff + "|position=" + renderer.transform.position.ToString("R")
                + "|scale=" + renderer.transform.lossyScale.ToString("R"));
        }
        foreach (var feature in Resources.FindObjectsOfTypeAll<ScriptableRendererFeature>())
        {
            string state = feature.GetType().FullName + "|" + AssetDatabase.GetAssetPath(feature) + "|id=" + feature.GetEntityId();
            foreach (string name in new[] { "_targetRenderers", "outlineMaterial", "dilationMaterial" })
            {
                var field = feature.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
                object value = field == null ? null : field.GetValue(feature);
                if (value is Array array) { state += "|" + name + ".Length=" + array.Length; }
                else if (value is Material material) { state += "|" + name + "=" + material.name + ":" + material.shader.name; }
                else if (field != null) { state += "|" + name + "=<null>"; }
            }
            record.featureState.Add(state);
        }
    }

    const string VegetationPartialWarning = "[Omni] Terrain vegetation was partially prepared";

    static void RecordMaterialBinding(SceneRecord record, Component owner, Material[] slots,
        Dictionary<Material, string> materialIds)
    {
        GlobalObjectId ownerId = GlobalObjectId.GetGlobalObjectIdSlow(owner);
        if (ownerId.targetObjectId == 0)
        {
            record.materialBindingsWithoutPersistentId += slots.Length;
            return;
        }
        var ids = new string[slots.Length];
        for (int i = 0; i < slots.Length; i++)
        {
            Material material = slots[i];
            if (material == null)
            {
                ids[i] = "<null>";
                continue;
            }
            if (!materialIds.TryGetValue(material, out string id))
            {
                GlobalObjectId materialId = GlobalObjectId.GetGlobalObjectIdSlow(material);
                id = materialId.targetObjectId == 0 ? "<no-persistent-id>" : materialId.ToString();
                materialIds.Add(material, id);
            }
            ids[i] = id;
            if (id == "<no-persistent-id>") record.materialBindingsWithoutPersistentId++;
        }
        record.materialBindings.Add(ownerId + "|" + string.Join("|", ids));
    }

    static void Inspect(Scene scene, SceneRecord record, string phase = null)
    {
        var materials = new HashSet<Material>();
        string step = phase ?? Step;
        var materialIds = step == "installed" || step == "restore"
            ? new Dictionary<Material, string>() : null;
        foreach (var root in scene.GetRootGameObjects())
        {
            // TerrainはRendererではないため、materialTemplateを別に観測して復元比較へ含める。
            foreach (var terrain in root.GetComponentsInChildren<Terrain>(true))
            {
                record.terrains++;
                if (terrain.materialTemplate != null) { materials.Add(terrain.materialTemplate); }
                if (materialIds != null)
                    RecordMaterialBinding(record, terrain, new[] { terrain.materialTemplate }, materialIds);
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            { record.missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject); }
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                record.renderers++;
                if (renderer.enabled && renderer.gameObject.activeInHierarchy) { record.activeRenderers++; }
                var slots = renderer.sharedMaterials;
                if (materialIds != null) RecordMaterialBinding(record, renderer, slots, materialIds);
                foreach (var material in slots)
                { if (material == null) { record.nullMaterials++; } else { materials.Add(material); } }
            }
            foreach (var camera in root.GetComponentsInChildren<Camera>(true))
            {
                record.cameras++;
                var radial = camera.GetComponents<Behaviour>().FirstOrDefault(c => c != null && c.GetType().FullName == "Omni.RadialCamera");
                if (radial != null)
                { record.radialCameras++; if (radial.enabled) { record.enabledRadialCameras++; } }
            }
        }
        // Terrain の Shader 既定 Queue は初回描画で初期化される。各工程で撮影後の値を比較する。
        if (!CaptureWithAuthoredOrigin(scene, record, phase))
            Capture(scene, record, phase);
        foreach (var material in materials.OrderBy(AssetDatabase.GetAssetPath))
        {
            string shaderPath = material.shader == null ? "<null>" : AssetDatabase.GetAssetPath(material.shader);
            record.materials.Add(AssetDatabase.GetAssetPath(material) + "|" + material.name + "|" + shaderPath
                + "|" + (material.shader == null ? "<null>" : material.shader.name) + "|queue=" + material.renderQueue
                + "|rawQueue=" + material.rawRenderQueue
                + "|keywords=" + string.Join(",", material.shaderKeywords.OrderBy(k => k)));
            if (material.shader != null && ShaderUtil.ShaderHasError(material.shader))
            { record.shaderErrors.AddRange(ShaderUtil.GetShaderMessages(material.shader)
                .Where(m => m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                .Select(m => shaderPath + ": " + m.message)); }
        }
    }

    static void CaptureWaterControls(Scene scene)
    {
        var ocean = scene.GetRootGameObjects().SingleOrDefault(root => root.name == "Ocean");
        if (ocean == null || !ocean.activeInHierarchy ||
            !ocean.GetComponents<MonoBehaviour>().Any(component => component != null &&
                component.isActiveAndEnabled && component.GetType().FullName == "WaterSystem.Water"))
            return;

        CaptureSubjectControls(scene, "water", ocean.SetActive);
    }

    static void CaptureLodControls(Scene scene)
    {
        const string meshPath = "Assets/ThirdParty/ShadingRateDemo/Grassland/Mesh/GrassLOD1.obj";
        var grass = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MeshRenderer>())
            .SingleOrDefault(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy &&
                renderer.TryGetComponent<MeshFilter>(out var filter) &&
                AssetDatabase.GetAssetPath(filter.sharedMesh) == meshPath);
        if (grass != null) CaptureSubjectControls(scene, "lod", visible => grass.enabled = visible);
    }

    static void CaptureSubjectControls(Scene scene, string subject, Action<bool> setVisible)
    {
        try
        {
            setVisible(false);
            Capture(scene, new SceneRecord { path = scene.path }, Step + "-" + subject + "-hidden");
        }
        finally { setVisible(true); }
        Capture(scene, new SceneRecord { path = scene.path }, Step + "-" + subject + "-restored");
    }

    static bool CaptureWithAuthoredOrigin(Scene scene, SceneRecord record, string phase)
    {
        if (scene.path != "Assets/ConversionTests/Scenes/LargeWorld.unity")
            return false;

        // Edit Mode の描画要求では、付属の FloatingOriginShift の LateUpdate が実行されない。
        // 先に同じ処理を通して、巨大座標の丸めで試験用の薄板の前後差が消えるのを防ぐ。
        var roots = scene.GetRootGameObjects().Select(item => item.transform).ToArray();
        var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>())
            .Single(item => item.enabled && item.cameraType == CameraType.Game);
        var shift = camera.GetComponents<MonoBehaviour>()
            .Single(item => item != null && item.GetType().FullName == "FloatingOriginShift");
        var shiftMethod = shift.GetType().GetMethod("ShiftIfNeeded", BindingFlags.Public | BindingFlags.Instance);
        if (shiftMethod == null || shiftMethod.ReturnType != typeof(bool) || shiftMethod.GetParameters().Length != 0)
            throw new InvalidOperationException("The sample's first-frame origin shift could not be identified.");

        var originalPositions = roots.Select(root => root.localPosition).ToArray();
        byte[] originalScene = File.ReadAllBytes(scene.path);
        try
        {
            if (!(bool)shiftMethod.Invoke(shift, null) || camera.transform.position.sqrMagnitude > 1e-6f)
                throw new InvalidOperationException("The sample's authored origin shift did not move the camera to the origin.");
            int capturesBefore = record.captures.Count;
            Capture(scene, record, phase);
            if (record.captures.Count != capturesBefore + 1)
                throw new InvalidOperationException("LargeWorld requires one image after the authored origin shift.");
            using (var hash = SHA256.Create())
                record.largeWorldSceneSha256 = BitConverter.ToString(hash.ComputeHash(originalScene)).Replace("-", "").ToLowerInvariant();
            string step = phase ?? Step;
            if (step == "convert" || step == "repeat" || step == "reenter")
                CaptureLargeWorldThinPlateControls(camera, record.path, step);
            record.captureNotes.Add("LargeWorld: executed FloatingOriginShift.ShiftIfNeeded before the Editor render.");
        }
        finally
        {
            for (int index = 0; index < roots.Length; index++)
                roots[index].localPosition = originalPositions[index];
            if (!originalScene.SequenceEqual(File.ReadAllBytes(scene.path)))
                throw new InvalidOperationException("The capture changed the LargeWorld scene asset.");
        }
        return true;
    }

    static void CaptureLargeWorldThinPlateControls(Camera camera, string scenePath, string step)
    {
        // These five authored pairs are independently checked against the original scene hash by the visual gate.
        string[] pairs = { "1e1_1e-6", "1e2_1e-6", "1e3_1e-6", "1e4_1e-6", "5e4_1e-6" };
        var names = new HashSet<string>(pairs.SelectMany(pair => new[] { "Red_" + pair, "Blue_" + pair }),
            StringComparer.Ordinal);
        var plates = camera.gameObject.scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>())
            .Where(renderer => names.Contains(renderer.name))
            .ToDictionary(renderer => renderer.name, StringComparer.Ordinal);
        if (plates.Count != names.Count || plates.Values.Any(renderer => !renderer.enabled))
            return;

        try
        {
            foreach (string colour in new[] { "red", "blue", "hidden" })
            {
                string prefix = colour == "red" ? "Red_" : "Blue_";
                foreach (var plate in plates)
                    plate.Value.enabled = colour != "hidden" && plate.Key.StartsWith(prefix, StringComparison.Ordinal);
                CaptureCamera(camera, new SceneRecord { path = scenePath }, step + "-large-world-" + colour);
            }
        }
        finally
        {
            foreach (var renderer in plates.Values)
                renderer.enabled = true;
        }
    }

    static void Capture(Scene scene, SceneRecord record, string step = null)
    {
        var cameras = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Camera>(true))
            .Where(c => c.enabled && c.gameObject.activeInHierarchy && c.cameraType == CameraType.Game)
            .OrderBy(c => c.depth).ToArray();
        if (cameras.Length == 0 && scene.path == ShipSetupScene && step == null)
        {
            CaptureShipSetup(scene, record);
            return;
        }
        if (cameras.Length == 0) { record.captureNotes.Add("Unavailable: no active Game camera"); return; }
        foreach (var camera in cameras)
        {
            if (camera.TryGetComponent<UniversalAdditionalCameraData>(out var data) && data.renderType == CameraRenderType.Overlay)
            { record.captureNotes.Add("Overlay camera is captured by its base: " + camera.name); continue; }
            if (scene.path == "Assets/Scenes/Cockpit/CockpitScene.unity" || scene.path == "Assets/Scenes/Oasis/OasisScene.unity")
            {
                CaptureAtFixedTimes(camera, record, step, 1f, 2f);
                continue;
            }
            if (scene.path.StartsWith("Assets/Samples/Universal RP/", StringComparison.Ordinal))
            {
                if (scene.path.EndsWith("/RendererFeatures/GlitchEffect/GlitchEffect.unity", StringComparison.Ordinal))
                {
                    if (cameras.Length != 1 || camera.name != "Main Camera")
                        throw new InvalidOperationException("Expected only the authored Glitch Main Camera.");
                    // 独立起動間で一致し、同じグリッチでも画面上で異なる二つの位相を使う。
                    CaptureAtFixedTimes(camera, record, step, 0.13f, 0.41f);
                    CaptureGlitchFeatureOff(scene, camera, step ?? Step);
                    continue;
                }
                if (scene.path.EndsWith("/RendererFeatures/DistortTunnel/DistortTunnel.unity", StringComparison.Ordinal))
                {
                    CaptureDistortTunnel(scene, camera, record, step);
                    continue;
                }
            }
            CaptureCamera(camera, record, step);
        }
    }

    static void CaptureAtFixedTimes(Camera camera, SceneRecord record, string step, float first, float second)
    {
        int count = record.captures.Count;
        CaptureCamera(camera, record, step, first);
        CaptureCamera(camera, record, step, second);
        if (record.captures.Count != count + 2)
            throw new InvalidOperationException("Two fixed-time captures are required for " + record.path);
    }

    static void CaptureGlitchFeatureOff(Scene scene, Camera camera, string step)
    {
        var rendererPath = Path.GetDirectoryName(scene.path).Replace('\\', '/') + "/Glitch_Renderer.asset";
        var authoredRenderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererPath);
        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (authoredRenderer == null || pipeline == null)
            throw new InvalidOperationException("The authored Glitch renderer is missing.");
        int index = Array.IndexOf(pipeline.rendererDataList.ToArray(), authoredRenderer);
        if (index < 0 || !camera.TryGetComponent<UniversalAdditionalCameraData>(out var data) ||
            data.scriptableRenderer != pipeline.GetRenderer(index))
            throw new InvalidOperationException("The Glitch camera did not select the authored renderer.");

        var feature = authoredRenderer.rendererFeatures.Single(item => item != null && item.name == "Render Glitch Objects");
        if (!feature.isActive)
            throw new InvalidOperationException("Render Glitch Objects is inactive in the authored scene.");
        try
        {
            feature.SetActive(false);
            CaptureAtFixedTimes(camera, new SceneRecord { path = scene.path }, step + "-glitch-off", 0.13f, 0.41f);
        }
        finally { feature.SetActive(true); }
    }

    static void CaptureDistortTunnel(Scene scene, Camera camera, SceneRecord record, string step)
    {
        var particles = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ParticleSystem>(true)).ToArray();
        var trails = new[] { "ThrusterTrail_A", "ThrusterTrail_B" }
            .Select(name => particles.Single(particle => particle.name == name).GetComponent<ParticleSystemRenderer>()).ToArray();
        if (trails.Any(renderer => renderer == null || !renderer.enabled || renderer.forceRenderingOff))
            throw new InvalidOperationException("DistortTunnel Trail renderers are missing or suppressed.");

        var authoredSeeds = particles.Select(particle => (particle.useAutoRandomSeed, particle.randomSeed)).ToArray();
        int count = record.captures.Count;
        var trailsHidden = new SceneRecord { path = scene.path };

        void CaptureFrames(SceneRecord destination, string phase)
        {
            foreach (float time in new[] { 1f, 2f })
            {
                foreach (var particle in particles)
                    particle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                for (int index = 0; index < particles.Length; index++)
                {
                    var particle = particles[index];
                    particle.useAutoRandomSeed = false;
                    particle.randomSeed = 0x4f4d4e49u + (uint)index;
                }
                foreach (var particle in particles)
                    particle.Simulate(time, false, true, true);
                CaptureCamera(camera, destination, phase, time);
            }
        }
        try
        {
            CaptureFrames(record, step);
            foreach (var trail in trails)
                trail.forceRenderingOff = true;
            CaptureFrames(trailsHidden, (step ?? Step) + "-trails-off");
        }
        finally
        {
            foreach (var trail in trails)
                trail.forceRenderingOff = false;
            for (int index = 0; index < particles.Length; index++)
            {
                var particle = particles[index];
                particle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                particle.randomSeed = authoredSeeds[index].randomSeed;
                particle.useAutoRandomSeed = authoredSeeds[index].useAutoRandomSeed;
            }
        }
        if (record.captures.Count != count + 2 || trailsHidden.captures.Count != 2)
            throw new InvalidOperationException("Two fixed-time captures and their Trail controls are required for " + record.path);
    }

    static void CaptureShipSetup(Scene scene, SceneRecord record)
    {
        // ShipSetup はカメラを持たないモデル設定用シーン。全工程で同じ試験カメラを使う。
        var worm = scene.GetRootGameObjects().Single(root => root.name == "Worm");
        var visible = worm.GetComponentsInChildren<Renderer>(false).Where(renderer => renderer.enabled).ToArray();
        if (visible.Length == 0)
            throw new InvalidOperationException("ShipSetup has no visible Worm renderers");
        var view = new GameObject("ShipSetup acceptance camera") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var camera = view.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(21, 19, 27, 255);
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 1000f;
            camera.fieldOfView = 42f;
            Vector3 direction = new Vector3(1f, 0.65f, -1f).normalized;
            Vector3 target = new Vector3(0f, 0f, 14.38f);
            view.transform.SetPositionAndRotation(target + direction * 440f, Quaternion.LookRotation(-direction));
            if (Step == "convert" || Step == "repeat" || Step == "reenter")
                view.AddComponent(Find("Omni.RadialCamera") ?? throw new InvalidOperationException("RadialCamera is unavailable"));

            CaptureCamera(camera, record, Step, 1f);
            var hidden = new SceneRecord { path = scene.path };
            try
            {
                foreach (var renderer in visible) renderer.enabled = false;
                CaptureCamera(camera, hidden, Step + "-worm-hidden", 1f);
            }
            finally { foreach (var renderer in visible) renderer.enabled = true; }
            var restored = new SceneRecord { path = scene.path };
            CaptureCamera(camera, restored, Step + "-worm-restored", 1f);
            if (record.captures.Count != 1 || hidden.captures.Count != 1 || restored.captures.Count != 1)
                throw new InvalidOperationException("ShipSetup subject captures are incomplete");
            record.captureNotes.Add("ShipSetup acceptance camera; the authored Scene has no Game camera");
        }
        finally { UnityEngine.Object.DestroyImmediate(view); }
    }

    static void CaptureCamera(Camera camera, SceneRecord record, string step, float? shaderTime = null)
    {
        var previous = camera.targetTexture;
        var active = RenderTexture.active;
        var rt = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGB32);
        var texture = new Texture2D(640, 360, TextureFormat.RGB24, false);
        try
        {
            // URP の描画要求で撮る。描画先は rt で、Camera の設定は変えない。
            var request = new RenderPipeline.StandardRequest { destination = rt };
            if (!RenderPipeline.SupportsRenderRequest(camera, request))
            { record.captureNotes.Add("Unavailable: StandardRequest is not supported for " + camera.name); return; }
            using (shaderTime.HasValue ? SampleCaptureClock.Begin(camera, shaderTime.Value) : null)
            {
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderPipeline.SubmitRenderRequest(camera, request);
            }
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, 640, 360), 0, 0);
            texture.Apply();
            string name = AssetDatabase.AssetPathToGUID(record.path) + "-" + record.captures.Count + ".png";
            string directory = Path.Combine(Output, "captures", step ?? Step);
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, name);
            File.WriteAllBytes(file, texture.EncodeToPNG());
            record.captures.Add(file);
            string timeNote = shaderTime.HasValue ? "; shaderTimeSeconds=" + shaderTime.Value : "";
            record.captureNotes.Add("StandardRequest: " + camera.name + timeNote + "; activeRenderers=" + record.activeRenderers
                + "; batchmode VFX visual coverage is not guaranteed");
        }
        catch (Exception ex) { record.captureNotes.Add("Failed: " + ex); }
        finally
        {
            camera.targetTexture = previous;
            RenderTexture.active = active;
            UnityEngine.Object.DestroyImmediate(texture);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }

    /// <summary>明示した全Sceneでビルドを試し、失敗Sceneを黙って除外しない。</summary>
    public static void Build()
    {
        Directory.CreateDirectory(Output);
        AssertAcceptanceIsolation();
        EnsurePipeline();
        // サンプル既存の公開ビルド準備を維持する（Water の Editor 専用参照を Player へ保存）。
        Type sampleBuild = Find("BuildSamples");
        MethodInfo bakeWater = sampleBuild?.GetMethod("BakeWaterResources", BindingFlags.Public | BindingFlags.Static);
        bakeWater?.Invoke(null, null);
        string[] paths = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
            .Select(AssetDatabase.GUIDToAssetPath).Where(p => Exclusion(p) == null).OrderBy(p => p).ToArray();
        if (Arg("-acceptanceBuildOrder") == "authored")
        {
            var eligible = new HashSet<string>(paths, StringComparer.Ordinal);
            paths = EditorBuildSettings.scenes.Where(scene => scene.enabled && eligible.Contains(scene.path))
                .Select(scene => scene.path).Concat(paths).Distinct(StringComparer.Ordinal).ToArray();
        }
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D12 });
        if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x)
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.runInBackground = true;
        if (paths.Length == 0) { throw new InvalidOperationException("No sample scenes to build"); }
        EditorBuildSettings.scenes = paths.Select(p => new EditorBuildSettingsScene(p, true)).ToArray();
        // BuildPipelineの直接呼出しでは、製品の公開ビルド準備APIを明示して呼ぶ契約。
        Type preparation = Find("Omni.Editor.Build.OmniRadialBuildPreparation");
        // 変換済みの複製には必ずOmniが入っている。準備APIが見つからないまま準備を省いてビルドしない。
        if (preparation == null)
        { throw new InvalidOperationException("Omni build preparation API is missing; the Player would be built without Radial preparation"); }
        bool radial;
        {
            preparation.GetMethod("Prepare", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { paths });
            object[] radialScope = { paths, null };
            radial = (bool)preparation.GetMethod("RequiresRadial", BindingFlags.Public | BindingFlags.Static).Invoke(null, radialScope);
            if (radial)
            {
                // Managerの全体生成と同じ公開入口。batchmodeでは遅延準備を待たず、全Build Sceneを明示準備する。
                Find("Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration")
                    .GetMethod("GenerateSidecars", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
            }
        }
        string executable = Path.Combine(Output, Step + "-binaries", "Sample.exe");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        { scenes = paths, locationPathName = executable, target = BuildTarget.StandaloneWindows64, options = BuildOptions.None });
        var summary = report.summary;
        File.WriteAllText(Path.Combine(Output, Step + ".json"), JsonUtility.ToJson(new BuildRecord
        { result = summary.result.ToString(), errors = summary.totalErrors, warnings = summary.totalWarnings,
          target = summary.platform.ToString(), unity = Application.unityVersion,
          executable = executable, scenes = paths, radialPreparation = radial,
          buildPipelineSeconds = summary.totalTime.TotalSeconds }, true));
        EditorApplication.Exit(summary.result == BuildResult.Succeeded && summary.totalErrors == 0 ? 0 : 1);
    }
    [Serializable] public class BuildRecord
    { public string result, target, unity; public int errors; public int warnings; public string executable; public string[] scenes; public bool radialPreparation; public double buildPipelineSeconds; }
}

sealed class SampleCaptureClock : ScriptableRendererFeature, IDisposable
{
    readonly HashSet<UniversalRendererData> renderers = new();
    Camera captureCamera;
    float clock;
    ClockPass beforeShadows;
    ClockPass afterShadows;

    public static IDisposable Begin(Camera camera, float time)
    {
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline))
            throw new InvalidOperationException("Expected URP for shader clock capture");
        var feature = CreateInstance<SampleCaptureClock>();
        feature.hideFlags = HideFlags.HideAndDontSave;
        feature.captureCamera = camera;
        feature.clock = time;
        try
        {
            foreach (var data in pipeline.rendererDataList)
            {
                if (!(data is UniversalRendererData renderer) || !feature.renderers.Add(renderer))
                    continue;
                renderer.rendererFeatures.Add(feature);
                renderer.SetDirty();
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
        beforeShadows = new ClockPass(RenderPassEvent.BeforeRenderingShadows, clock);
        afterShadows = new ClockPass(RenderPassEvent.AfterRenderingShadows, clock);
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
    {
        if (data.cameraData.camera != captureCamera)
            return;
        renderer.EnqueuePass(beforeShadows);
        renderer.EnqueuePass(afterShadows);
    }

    void IDisposable.Dispose()
    {
        foreach (var renderer in renderers)
        {
            renderer.rendererFeatures.Remove(this);
            renderer.SetDirty();
        }
        renderers.Clear();
        DestroyImmediate(this);
    }

    sealed class ClockPass : ScriptableRenderPass
    {
        sealed class PassData { public float time; }
        readonly float clock;

        public ClockPass(RenderPassEvent stage, float time)
        {
            renderPassEvent = stage;
            clock = time;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            using var builder = graph.AddRasterRenderPass<PassData>("Omni diagnostic capture time", out var data);
            builder.AllowPassCulling(false);
            builder.AllowGlobalStateModification(true);
            data.time = clock;
            builder.SetRenderFunc(static (PassData payload, RasterGraphContext context) =>
            {
                float t = payload.time;
                const float delta = 1f / 60f;
                float prev = t - delta;
                var cmd = context.cmd;
                cmd.SetGlobalVector(Shader.PropertyToID("_Time"), t * new Vector4(1f / 20f, 1f, 2f, 3f));
                cmd.SetGlobalVector(Shader.PropertyToID("_SinTime"), new Vector4(Mathf.Sin(t / 8f), Mathf.Sin(t / 4f), Mathf.Sin(t / 2f), Mathf.Sin(t)));
                cmd.SetGlobalVector(Shader.PropertyToID("_CosTime"), new Vector4(Mathf.Cos(t / 8f), Mathf.Cos(t / 4f), Mathf.Cos(t / 2f), Mathf.Cos(t)));
                cmd.SetGlobalVector(Shader.PropertyToID("unity_DeltaTime"), new Vector4(delta, 60f, delta, 60f));
                cmd.SetGlobalVector(Shader.PropertyToID("_TimeParameters"), new Vector4(t, Mathf.Sin(t), Mathf.Cos(t), 0f));
                cmd.SetGlobalVector(Shader.PropertyToID("_LastTimeParameters"), new Vector4(prev, Mathf.Sin(prev), Mathf.Cos(prev), 0f));
            });
        }
    }
}
