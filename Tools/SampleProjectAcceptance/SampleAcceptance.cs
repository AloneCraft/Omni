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
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;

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

    [Serializable] public class RsuvBodyCapture
    {
        public string objectId;
        public string name;
        public int seed;
        public int appearanceBits;
        public int authoredFps;
        public int fpsOffset;
        public float timeOffsetSeconds;
        public Vector3 localScale;
        public int requestedFrame;
        public int renderedFrame;
        public int transitionStep;
        public int animationFrom;
        public int animationTo;
    }

    [Serializable] public class MirrorReflectionCapture
    {
        public string file, camera;
        public int width, height;
        public float near, far;
        public bool radialCamera;
        public Matrix4x4 view, projection;
    }

    [Serializable] public class FogCameraRenderObservation
    {
        public string stage, camera, renderType, rendererAssetPath;
        public int rendererIndex = -1;
        public float shaderTime;
    }

    [Serializable] public class ProjectionCameraObservation
    {
        public string stage, file, camera, renderer, renderingMode, pipeline, logicalFar;
        public float seconds, cameraNear, cameraFar, maxShadowDistance, authoredFar, appliedFar;
        public bool hasProjectionClip;
        public Matrix4x4 projection, culling;
        public string[] visibleProbes;
        public int visibleLights;
    }

    [Serializable] public class ToonLightingObservation
    {
        public string stage, file, camera, ambientMode, sun;
        public Color ambientSky, ambientEquator, ambientGround;
        public float ambientIntensity, reflectionIntensity;
        public int mainLightIndex;
        public string[] lights, rendererPoses, materialSlots;
    }

    [Serializable] public class TerrainSurfaceObservation
    {
        public string stage, file, camera, terrain, material, shader, graphTarget, backend, fault, patchShader;
        public string shaderAsset, patchShaderAsset;
        public bool nativeHeightmap, nativeFoliage, backendSuppressesNative, patchMeshInstancing;
        public int registeredPatches, meshPatches, enabledPatches, frustumCandidates;
        public int nativeNormalMapBindings, nativeNormalMapWidth, nativeNormalMapHeight;
        public Vector4 drawSplitProjection, drawEyeRelative;
        public Vector3 drawCameraPosition;
        public float drawNear, drawFar, drawLogicalNear;
        public float drawTerrainMaxEyeDepth, drawCullingMatrixMaxDelta;
        public bool drawUsesPhysicalCulling;
        public int detailPrototypes, detailMeshes, enabledDetailMeshes;
        public string[] patchPasses;
        public string[] detailShaders;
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
        public List<MissingScriptReference> missingScriptReferences = new List<MissingScriptReference>();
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
        public string sourceAdjustment;
        public List<string> captures = new List<string>();
        public List<string> captureNotes = new List<string>();
        public List<SampleCaptureTiming> fixedTimeCaptures = new List<SampleCaptureTiming>();
        public MirrorReflectionCapture mirrorReflectionTexture;
        public List<FogCameraRenderObservation> urpFogCameraRenderers = new();
        public List<ProjectionCameraObservation> oasisCameraObservations = new();
        public List<ProjectionCameraObservation> toonCameraObservations = new();
        public List<ToonLightingObservation> fireflyLightingObservations = new();
        public List<TerrainSurfaceObservation> terrainSurfaceObservations = new();
        public List<RsuvBodyCapture> rsuvBodies = new List<RsuvBodyCapture>();
        public List<string> rendererState = new List<string>();
        public List<string> featureState = new List<string>();
        // 変換エラーのうち、名称・タグから対象外候補として挙げたもの。合意済みの除外ではない。
        public List<string> outOfScopeConversionErrors = new List<string>();
    }

    [Serializable] public class MissingScriptReference
    {
        public string hierarchyPath;
        public string assetPath;
        public string objectFileId;
        public int count;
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
    const string ParticleShowcaseScene = "Assets/Samples/Shader Graph/17.6.0/ParticleShaders/URP_Particles_Shaders.unity";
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

    public static void PrepareWaterBaseline()
    {
        AssertAcceptanceIsolation();
        // On a fresh import WaterManager can initialize before the generated settings contain any assets.
        // Persist the starter project's resource references before opening the baseline in another Editor process.
        BakeWaterResources();
        const string assetPath = "Assets/Resources/WaterSystemSettings.asset";
        var settings = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
        var resources = settings?.GetType().GetField("_resources")?.GetValue(settings);
        if (resources?.GetType().GetMethod("ValidateResources")?.Invoke(resources, null) is not true)
            throw new InvalidOperationException("Water resource preparation failed: " + assetPath);
        // 水面は、水中の物の深度を _CameraDepthTexture から読む。配布元の URP 設定は試験用に作った物で、既定の AfterTransparents では
        // 水面を描く時に深度がまだ無い。標準と対数の両方が同じ深度を読む設定にそろえる。
        var renderers = (GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset)?.rendererDataList.ToArray()
            .OfType<UniversalRendererData>().ToArray();
        if (renderers == null || renderers.Length == 0)
            throw new InvalidOperationException("Water acceptance requires a Universal Renderer.");
        foreach (var renderer in renderers)
        {
            renderer.copyDepthMode = CopyDepthMode.AfterOpaques;
            EditorUtility.SetDirty(renderer);
        }
        AssetDatabase.SaveAssets();
        EditorApplication.Exit(0);
    }

    public static void PrepareFantasyLoaderPipeline()
    {
        AssertAcceptanceIsolation();
        const string settingsPath = "Assets/ThirdParty/FantasyKingdom/URP/Settings";
        string[] tierNames = { "Mobile Low", "Mobile High", "PC Low", "PC High" };
        string[] assetNames = { "Mobile Low", "Mobile High", "Desktop Low", "Desktop" };
        var qualityNames = QualitySettings.names;
        if (!qualityNames.SequenceEqual(tierNames))
            throw new InvalidOperationException("Unexpected Fantasy Kingdom quality settings.");

        var pipelines = new UniversalRenderPipelineAsset[assetNames.Length];
        var assets = new string[assetNames.Length];
        for (int index = 0; index < assetNames.Length; index++)
        {
            string assetName = assetNames[index];
            assets[index] = settingsPath + "/" + assetName + ".asset";
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assets[index]);
            string rendererPath = settingsPath + "/" + assetName + " Renderer.asset";
            var renderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererPath);
            if (pipeline == null || renderer == null)
                throw new InvalidOperationException("Missing Fantasy Kingdom rendering assets: " + assetName);

            var registeredRenderers = new SerializedObject(pipeline).FindProperty("m_RendererDataList");
            var features = renderer.rendererFeatures;
            if (registeredRenderers == null || registeredRenderers.arraySize == 0
                || registeredRenderers.GetArrayElementAtIndex(0).objectReferenceValue != renderer
                || features.Count < 2 || features[0] is not FullScreenPassRendererFeature height || height.name != "HeightFog"
                || features[1] is not FullScreenPassRendererFeature cube || cube.name != "CubeMapFog"
                || !height.isActive || !cube.isActive || height.passMaterial == null || cube.passMaterial == null)
                throw new InvalidOperationException("Missing authored Height Fog or Cube Fog: " + rendererPath);
            pipelines[index] = pipeline;
        }

        int initialQuality = QualitySettings.GetQualityLevel();
        for (int index = 0; index < pipelines.Length; index++)
        {
            QualitySettings.SetQualityLevel(index, false);
            QualitySettings.renderPipeline = pipelines[index];
        }
        QualitySettings.SetQualityLevel(initialQuality, false);
        GraphicsSettings.defaultRenderPipeline = pipelines[initialQuality];
        AssetDatabase.SaveAssets();
        File.WriteAllText(Path.Combine(Output, Step + ".json"), JsonUtility.ToJson(new FantasyLoaderPipelineRecord
        {
            currentQuality = qualityNames[initialQuality],
            qualityNames = qualityNames,
            pipelineAssets = assets,
        }, true));
        EditorApplication.Exit(0);
    }

    [Serializable] sealed class FantasyLoaderPipelineRecord
    {
        public string currentQuality;
        public string[] qualityNames;
        public string[] pipelineAssets;
    }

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

    public static void ProbeFantasyNormalizedDepth()
    {
        AssertAcceptanceIsolation();
        const string graph = "Assets/Radial/User/ThirdParty/FantasyKingdom/Scripts/Fog/URP_FogShader.shadergraph";
        AssetDatabase.ImportAsset(graph, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(graph);
        if (!shader || ShaderUtil.ShaderHasError(shader))
            throw new InvalidOperationException("The Fantasy normalized depth control could not import its converted graph.");
        Run(null);
    }

    static void BindCollisionHandShaderContrast()
    {
        AssertAcceptanceIsolation();
        const string sourceId = "1a75760eafd771844a9930bf6651ed40";
        const string sourceName = "Hidden/SG_Hand";
        const string relativeVfxPath = "Assets/Samples/Visual Effect Graph/17.6.0/VFXLearningTemplates/VFX/CollisionAdvanced.vfx";
        string sourceGraph = AssetDatabase.GUIDToAssetPath(sourceId);
        string expectedBinding = $"m_Shader: {{fileID: -6465566751694194690, guid: {sourceId}, type: 3}}";
        string expectedName = "m_ShaderName: " + sourceName;
        string sourceVfx = File.ReadAllText(relativeVfxPath);
        foreach (string expected in new[] { expectedBinding, expectedName })
        {
            int index = sourceVfx.IndexOf(expected, StringComparison.Ordinal);
            if (index < 0 || index != sourceVfx.LastIndexOf(expected, StringComparison.Ordinal))
                throw new InvalidOperationException("The authored Collision Advanced mesh binding differs from the contrast input.");
        }
        if (AssetDatabase.LoadAssetAtPath<Shader>(sourceGraph)?.name != sourceName)
            throw new InvalidOperationException("The authored Collision Advanced hand shader was not resolved.");
        var converter = Find("Omni.Converter.RadialMaterialConverter");
        var convertGraph = converter?.GetMethod("ConvertShaderGraph", new[] { typeof(string) });
        string convertedPath = convertGraph?.Invoke(null, new object[] { sourceGraph }) as string;
        if (string.IsNullOrEmpty(convertedPath)) throw new InvalidOperationException("The isolated hand shader could not be generated.");
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(convertedPath);
        if (!shader || ShaderUtil.ShaderHasError(shader) ||
            !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out string guid, out long localId) || guid == sourceId)
            throw new InvalidOperationException("The generated hand shader is invalid or matches the source asset.");
        string replacement = $"m_Shader: {{fileID: {localId}, guid: {guid}, type: 3}}";
        File.WriteAllText(relativeVfxPath, sourceVfx.Replace(expectedBinding, replacement)
            .Replace(expectedName, "m_ShaderName: " + shader.name), new UTF8Encoding(false));
        AssetDatabase.ImportAsset(relativeVfxPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        File.WriteAllLines(Path.Combine(Output, "vfx-collision-hand-contrast.txt"),
            new[] { relativeVfxPath, sourceGraph, expectedBinding, convertedPath, replacement, shader.name });
    }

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
        return path switch
        {
            "Assets/Samples/Shader Graph/17.6.0/FeatureExamples/Scenes/BiRPFeatureExamplesScene.unity" => "Built-in Render Pipeline sample outside URP support",
            "Assets/Samples/Shader Graph/17.6.0/FeatureExamples/Scenes/HDRPFeatureExampleScene.unity" or
            "Assets/Samples/Shader Graph/17.6.0/ParticleShaders/HDRP_Particles_Shaders.unity" or
            "Assets/Samples/Shader Graph/17.6.0/ProductionReady/Scenes/HDRPProductionReadyShaders.unity" or
            "Assets/Samples/Shader Graph/17.6.0/Terrain/Scenes/TerrainHDRP.unity" or
            "Assets/Samples/Visual Effect Graph/17.6.0/VFXLearningTemplates/Scenes/HDRP_VFX_Learning_Templates.unity" => "HDRP sample outside URP support",
            _ => null
        };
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
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.alonecraft.omni/package.json");
            report.packageRoot = info == null ? null : info.resolvedPath;
            report.packageVersion = info == null ? null : info.version;
            var switchType = Find("Omni.Editor.Manager.RadialRenderingSwitch");
            if ((mode != null || Step == "installed") && switchType == null)
            { throw new InvalidOperationException("Distributed Omni assembly is unavailable"); }
            if (mode == "Logarithmic" && Environment.GetCommandLineArgs().Contains("-acceptanceVfxHandShaderContrast"))
                BindCollisionHandShaderContrast();
            string[] paths = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToArray();
            if (Environment.GetCommandLineArgs().Contains("-acceptanceTerrainParallaxControl"))
                paths = paths.Where(path => path == TerrainUrpScene).ToArray();
            if (Environment.GetCommandLineArgs().Contains("-acceptanceParticleShowcaseControls"))
                paths = paths.Where(path => path == ParticleShowcaseScene).ToArray();
            if (Environment.GetCommandLineArgs().Contains("-acceptanceFantasyFogDepthTrial"))
                paths = paths.Where(path => path == SamplePlayerAcceptance.FantasyDemoScene).ToArray();
            if (mode == "Logarithmic" && Arg("-acceptanceDeferFantasyLoader") == "1")
                paths = paths.Where(path => path != SamplePlayerAcceptance.FantasyLoaderScene).ToArray();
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
                bool fixedRsuvInput = IsRsuvScene(path);
                var previousRandom = fixedRsuvInput ? UnityEngine.Random.state : default;
                try
                {
                    var scenePipeline = ResolveSceneQualityPipeline(path, previousQualityPipeline);
                    if (QualitySettings.renderPipeline != scenePipeline) QualitySettings.renderPipeline = scenePipeline;
                    record.scenePipeline = AssetDatabase.GetAssetPath(scenePipeline ?? GraphicsSettings.defaultRenderPipeline);
                    if (path == WaterScene) BakeWaterResources();
                    if (fixedRsuvInput) UnityEngine.Random.InitState(RsuvSeed);
                    Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    if (fixedRsuvInput && scene.name == "Agora")
                    {
                        // 個体のスケールを確定してから対数側のTransformへ取り込む。
                        foreach (var body in GetRsuvBodies(scene, Find("BodyRSUV")))
                            SampleRsuvInput.InitializeAgoraBody(body);
                    }
                    if (Step == "baseline" && path == ShadingRateLodScene) PrepareLodMeshMaterial(scene, record);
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
                    if (path == ShadingRateLodScene) CaptureLodControls(scene);
                    if (path == ShadingRateMdiScene) CaptureMdiControls(scene);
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
                finally
                {
                    if (fixedRsuvInput) UnityEngine.Random.state = previousRandom;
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
            HistoryCapture.RestoreQualityPipeline(previousQualityPipeline);
            Application.logMessageReceived -= callback;
            Save(report);
        }
        Debug.Log("[SAMPLE] DONE step=" + Step + " scenes=" + report.scenes.Count + " failures=" + failed);
        if (failed == 0 && (HistoryCapture.Start(report, mode == "Logarithmic") || StartWaterFrameCapture(report))) return;
        // Baseline defects remain data, not a reason to suppress subsequent Omni diagnosis.
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }

    static bool StartWaterFrameCapture(Report report)
    {
        if (!report.scenes.Any(scene => scene.path == WaterScene && scene.exclusion == null)) return false;
        EditorSceneManager.OpenScene(WaterScene);
        SessionState.SetBool(WaterSession, true);
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        return true;
    }

    static class HistoryCapture
    {
        const string PlanKey = "Omni.SampleAcceptance.History";
        const string DeadlineKey = PlanKey + ".Deadline";
        const double CaptureTimeoutSeconds = 75;
        const string KeepFrame = "/URP Package Samples/RendererFeatures/KeepFrame/KeepFrame.unity";
        const string TrailEffect = "/URP Package Samples/RendererFeatures/TrailEffect/TrailEffect.unity";

        [Serializable]
        sealed class Plan
        {
            public string[] scenes;
            public int index;
            public bool radial;
            public string previousQualityPipeline;
        }

        public static bool IsSampleStage => Step is "baseline" or "installed" or "convert" or "repeat" or "restore" or "reenter";

        public static bool IsHistoryScene(string path) => path.StartsWith("Assets/Samples/Universal RP/", StringComparison.Ordinal) &&
            (path.EndsWith(KeepFrame, StringComparison.Ordinal) || path.EndsWith(TrailEffect, StringComparison.Ordinal));

        static bool IsVfxScene(string path) => path == (Arg("-acceptanceVfxScene") ?? VfxLearningScene);

        public static bool NeedsPlayMode(string path) => IsHistoryScene(path) || IsVfxScene(path);

        public static void RestoreQualityPipeline(RenderPipelineAsset previous)
        {
            if (QualitySettings.renderPipeline == previous) return;
            // Unload the sample before its authored renderer becomes unavailable.
            if (!EditorApplication.isPlaying && NeedsPlayMode(SceneManager.GetActiveScene().path))
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            QualitySettings.renderPipeline = previous;
        }

        public static bool Start(Report report, bool radial)
        {
            if (!IsSampleStage) return false;
            var scenes = report.scenes.Where(scene => scene.exclusion == null && NeedsPlayMode(scene.path))
                .Select(scene => scene.path).ToArray();
            if (scenes.Length == 0) return false;
            SessionState.SetString(PlanKey, JsonUtility.ToJson(new Plan
            {
                scenes = scenes, radial = radial,
                previousQualityPipeline = AssetDatabase.GetAssetPath(QualitySettings.renderPipeline)
            }));
            Subscribe();
            EditorApplication.delayCall += OpenNext;
            return true;
        }

        [InitializeOnLoadMethod]
        static void AfterDomainReload()
        {
            if (SessionState.GetString(PlanKey, "") != "") Subscribe();
        }

        static void Subscribe()
        {
            EditorApplication.playModeStateChanged -= PlayStateChanged;
            EditorApplication.playModeStateChanged += PlayStateChanged;
            EditorApplication.update -= CheckDeadline;
            EditorApplication.update += CheckDeadline;
        }

        static Plan CurrentPlan() => JsonUtility.FromJson<Plan>(SessionState.GetString(PlanKey, ""));

        static void LogVfxCapture(string milestone) =>
            Debug.Log(FormattableString.Invariant($"[VFX-CAPTURE] {Step} {milestone} editorSeconds={EditorApplication.timeSinceStartup:F3}"));

        static void CheckDeadline()
        {
            float deadline = SessionState.GetFloat(DeadlineKey, 0);
            if (deadline > 0 && EditorApplication.timeSinceStartup > deadline)
                Finish(new TimeoutException($"The frame sequence did not finish within {CaptureTimeoutSeconds} seconds."));
        }

        static void OpenNext()
        {
            var plan = CurrentPlan();
            try
            {
                if (plan.index == plan.scenes.Length) { Finish(null); return; }
                QualitySettings.renderPipeline = ResolveSceneQualityPipeline(plan.scenes[plan.index], QualitySettings.renderPipeline);
                EditorSceneManager.OpenScene(plan.scenes[plan.index], OpenSceneMode.Single);
                if (IsVfxScene(plan.scenes[plan.index])) LogVfxCapture("play-mode-scheduled");
                EditorApplication.delayCall += EditorApplication.EnterPlaymode;
            }
            catch (Exception error) { Finish(error); }
        }

        static void PlayStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode) { EditorApplication.delayCall += OpenNext; return; }
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            try
            {
                var plan = CurrentPlan();
                var scene = SceneManager.GetActiveScene();
                if (scene.path != plan.scenes[plan.index])
                    throw new InvalidOperationException("Play Mode opened an unexpected sample scene: " + scene.path);
                // The Editor process timeout covers the native Play Mode transition. This deadline measures frame capture.
                SessionState.SetFloat(DeadlineKey, (float)(EditorApplication.timeSinceStartup + CaptureTimeoutSeconds));
                if (IsVfxScene(scene.path))
                {
                    LogVfxCapture("play-mode-entered");
                    string batchPath = Arg("-acceptanceVfxBatch");
                    if (batchPath == null) ObserveVfx(scene, plan.radial);
                    else ObserveVfxBatch(scene, plan.radial, batchPath);
                }
                else new Observation(scene, plan.radial).Begin();
            }
            catch (Exception error) { Finish(error); }
        }

        static void Finish(Exception error)
        {
            var plan = CurrentPlan();
            if (plan != null)
            {
                RestoreQualityPipeline(string.IsNullOrEmpty(plan.previousQualityPipeline) ? null :
                    AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(plan.previousQualityPipeline));
            }
            SessionState.EraseString(PlanKey);
            SessionState.EraseFloat(DeadlineKey);
            EditorApplication.playModeStateChanged -= PlayStateChanged;
            EditorApplication.update -= CheckDeadline;
            if (error != null)
            {
                File.WriteAllText(Path.Combine(Output, Step + "-history-error.txt"), error.ToString());
                Debug.LogException(error);
            }
            else
            {
                var report = JsonUtility.FromJson<Report>(File.ReadAllText(Path.Combine(Output, Step + ".json")));
                if (StartWaterFrameCapture(report)) return;
            }
            EditorApplication.delayCall += () => EditorApplication.Exit(error == null ? 0 : 1);
        }

        static void Advance()
        {
            var plan = CurrentPlan();
            plan.index++;
            SessionState.SetString(PlanKey, JsonUtility.ToJson(plan));
            SessionState.EraseFloat(DeadlineKey);
            EditorApplication.ExitPlaymode();
        }

        static void SaveCaptureTimings(string scene, IEnumerable<SampleCaptureTiming> timings)
        {
            var report = JsonUtility.FromJson<Report>(File.ReadAllText(Path.Combine(Output, Step + ".json")));
            report.scenes.Single(record => record.path == scene).fixedTimeCaptures.AddRange(timings);
            Save(report);
        }

        [Serializable]
        sealed class VfxGraphObservation
        {
            public string id, objectName, asset;
            public uint seed;
            public long aliveParticles;
        }

        [Serializable]
        sealed class VfxCameraView
        {
            public Vector3 position;
            public Quaternion rotation;
            public Vector2 lensShift;
            public float fieldOfView, orthographicSize, near, logicalNear, authoredNear;
            public bool orthographic;

            public VfxCameraView(Camera camera, float authoredNear, float logicalNear)
            {
                position = camera.transform.position;
                rotation = camera.transform.rotation;
                lensShift = camera.lensShift;
                fieldOfView = camera.fieldOfView;
                orthographicSize = camera.orthographicSize;
                near = camera.nearClipPlane;
                this.authoredNear = authoredNear;
                this.logicalNear = logicalNear;
                orthographic = camera.orthographic;
            }
        }

        [Serializable]
        sealed class VfxParticleSystemFrame
        {
            public long[] alive;
        }

        [Serializable]
        sealed class VfxReceipt
        {
            public string scene;
            public string camera, targetId;
            public string display;
            public string visualEffectAssetPath;
            public string[] shaderGraphDependencies;
            public VfxCameraView authoredView;
            public int graphCount;
            public long aliveParticles;
            public uint simulationFrames, targetSeed;
            public float simulationSeconds;
            public bool radial;
            public int capturedCameraFrames;
            public long[] frameParticleCounts;
            public VfxCameraView[] frameViews;
            public bool taaHistoryReset, usesTemporalAntialiasing;
            public bool frozenSceneClock;
            public string temporaryDecalRenderer;
            public int temporaryLedCoverQueue;
            public string actorMesh;
            public string actorShadowCastingMode;
            public int sampledAnimators;
            public bool temporarilyActivated;
            public string[] animatorPoseHashes;
            public string[] particleSystemNames;
            public VfxParticleSystemFrame[] particleSystemFrames;
            public VfxGraphObservation[] graphs;
        }

        [Serializable]
        sealed class VfxBatch
        {
            public VfxBatchTarget[] targets;
        }

        [Serializable]
        sealed class VfxBatchTarget
        {
            public int slot;
            public string id;
            public uint[] frames;
            public float fieldOfView;
            public bool freezeScene;
            public bool activateInactive;
            public bool fixedCamera;
            public bool enableDecalFeature;
            public bool compareLedDepthTest;
            public bool encodeLedAttachmentDepth;
            public bool muteLedForward;
            public bool ledCoverFirst;
            public bool ledCoverLast;
            public bool flipbookNativeClipXY = false;
            public string flipbookGeometryControl = null;
            public string brushStrokeControl = null;
            public string cubeControl = null;
            public bool recordGeneratedVfx = false;
            [NonSerialized] public bool reusePausedSimulation;
            public string mutedVfxOutput = null;
            public string backLetterPassControl = null;
            public bool suppressActorShadows;
        }

        static object ReadVfxShaderResource(string path)
        {
            var resourceType = Type.GetType("UnityEditor.VFX.VisualEffectResource, UnityEditor.VFXModule", throwOnError: true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            return resourceType.GetMethod("GetResourceAtPath", flags, null, new[] { typeof(string) }, null)
                ?.Invoke(null, new object[] { path })
                ?? throw new InvalidOperationException("Could not load the generated VFX shader resource: " + path);
        }

        [Serializable]
        sealed class VfxBrushDepthInputs
        {
            public VfxBrushDepthShader[] outputs = null;
        }

        [Serializable]
        sealed class VfxBrushDepthShader
        {
            public string output = null;
            public string sourceSha256 = null;
            public string sha256 = null;
        }

        static Action OverrideVfxBrushStroke(VisualEffectAsset asset, string output, string control, bool radial, string cubeControl)
        {
            AssertAcceptanceIsolation();
            string path = AssetDatabase.GetAssetPath(asset);
            if (control is "cameraRasterDepth" or "cameraImplicitDepth")
            {
                if (Path.GetFileName(path) is not ("StripGPUEvent.vfx" or "MultiStripSingleBurst.vfx"))
                    throw new InvalidOperationException("The camera depth controls require one of the Strip exhibits.");
                return radial ? OverrideVfxCameraDepth(path, output, control) : null;
            }
            if (Path.GetFileName(path) != "TexIndexAdvanced.vfx")
                throw new InvalidOperationException("The brush stroke control requires the original TexIndexAdvanced asset.");
            if (control is "explicitRasterDepth" or "fragmentWarpDepth" or "letterRaster" or
                "letterBackFragment" or "letterFrontBorderFragment" or "letterAllFragment")
                return radial ? OverrideVfxBrushDepthPair(path, output, control, cubeControl) : null;
            string outputName = control switch
            {
                "muteFront" or "frontDepthAlways" => "Front BrushStroke",
                "muteBack" => "Back BrushStroke",
                _ => throw new InvalidOperationException("Unknown brush stroke control: " + control),
            };
            bool bypassDepth = control == "frontDepthAlways";
            if (bypassDepth && !radial) return null;
            return OverrideVfxOutput(path, output, outputName, control, radial, bypassDepth);
        }

        static Action OverrideVfxCameraDepth(string path, string output, string mode)
        {
            object resource = ReadVfxShaderResource(path);
            var active = new List<(Shader shader, string original)>();
            const string depthOutput = ", out float omniDepth : SV_Depth";
            const string rasterInitialization = "omniDepth = i.VFX_VARYING_POSCS.z;";
            var calls = new System.Text.RegularExpressions.Regex(
                @"(?m)^[ \t]*omniDepth = OmniVfxResolveFragmentDepth\([^\r\n]+\);[ \t]*(?:\r?\n|$)");
            try
            {
                int count = (int)Call(resource, "GetShaderSourceCount");
                for (int index = 0; index < count; ++index)
                {
                    if (Call(resource, "GetShader", index) is not Shader shader) continue;
                    string original = (string)Call(resource, "GetShaderSource", index);
                    int resolves = calls.Matches(original).Count;
                    if (resolves == 0) continue;
                    string patched = calls.Replace(original, string.Empty);
                    if (mode == "cameraImplicitDepth")
                    {
                        if (original.Split(depthOutput, StringSplitOptions.None).Length != resolves + 1 ||
                            original.Split(rasterInitialization, StringSplitOptions.None).Length != resolves + 1)
                            throw new InvalidOperationException("The camera depth control found a different fragment signature.");
                        patched = patched.Replace(depthOutput, string.Empty)
                            .Replace(rasterInitialization, "float " + rasterInitialization);
                    }
                    string log = Path.Combine(output, $"{Step}-{mode}-{index}");
                    File.WriteAllText(log + "-original.shader.txt", original);
                    File.WriteAllText(log + "-control.shader.txt", patched);
                    active.Add((shader, original));
                    ShaderUtil.UpdateShaderAsset(shader, patched, true);
                    if (ShaderUtil.ShaderHasError(shader))
                        throw new InvalidOperationException("The camera depth control did not compile: " + shader.name);
                }
                if (active.Count == 0)
                    throw new InvalidOperationException("The camera depth control found no converted camera passes.");
                return Restore;
            }
            catch
            {
                Restore();
                throw;
            }

            void Restore()
            {
                foreach (var (shader, original) in active)
                    ShaderUtil.UpdateShaderAsset(shader, original, true);
            }
        }

        static Action OverrideVfxOutput(string path, string output, string outputName, string control, bool radial,
            bool bypassDepth = false)
        {
            var (shader, original, shaderName) = ReadVfxBrushShader(ReadVfxShaderResource(path), outputName);
            if (radial && !original.Contains("RadialVfxInject.hlsl", StringComparison.Ordinal))
                throw new InvalidOperationException("The output control did not select a logarithmic shader: " + outputName);

            string patched;
            if (bypassDepth)
            {
                var forward = System.Text.RegularExpressions.Regex.Matches(original,
                    @"(?m)^[ \t]*Name[ \t]+""UniversalForward(?:Only)?""");
                int start = forward.Count == 1 ? forward[0].Index : -1;
                int next = start < 0 ? -1 : original.IndexOf("HLSLPROGRAM", start, StringComparison.Ordinal);
                if (next < 0 ||
                    original.Substring(start, next - start).Contains("ZTest", StringComparison.Ordinal))
                    throw new InvalidOperationException("The brush stroke expects one forward pass with an inherited depth test.");
                patched = original.Insert(next, "ZTest Always\n    ");
            }
            else
            {
                // Skip both color and depth contributions of this output.
                var fragment = new System.Text.RegularExpressions.Regex(@"\bfrag\s*\([^{};]*\)\s*(?::\s*\w+\s*)?\{");
                int passCount = System.Text.RegularExpressions.Regex.Matches(original, @"(?m)^[ \t]*Pass\s*\{").Count;
                if (passCount == 0 || fragment.Matches(original).Count != passCount)
                    throw new InvalidOperationException("The output control cannot mask all passes: " + outputName);
                patched = fragment.Replace(original, "$0\n    clip(-1.0f);");
            }

            string log = Path.Combine(output, $"{Step}-brush-{control}");
            File.WriteAllText(log + "-name.txt", shaderName);
            File.WriteAllText(log + "-original.shader.txt", original);
            File.WriteAllText(log + "-control.shader.txt", patched);
            try
            {
                ShaderUtil.UpdateShaderAsset(shader, patched, true);
                if (ShaderUtil.ShaderHasError(shader))
                    throw new InvalidOperationException("The brush stroke control did not compile for " + outputName);
                return Restore;
            }
            catch
            {
                Restore();
                throw;
            }

            void Restore() => ShaderUtil.UpdateShaderAsset(shader, original, true);
        }

        static (Shader shader, string original, string name) ReadVfxBrushShader(object resource, string outputName)
        {
            int count = (int)Call(resource, "GetShaderSourceCount");
            var sources = Enumerable.Range(0, count).Select(i => (index: i,
                name: (string)Call(resource, "GetShaderSourceName", i))).ToArray();
            // 角括弧内はアセットとシステム名で、出力コンテキスト名はその後ろに続く。
            string label = " " + outputName;
            var matches = sources.Where(source =>
                (source.name.EndsWith(label, StringComparison.Ordinal) ||
                 source.name.Contains(label + " - ", StringComparison.Ordinal)) &&
                Call(resource, "GetShader", source.index) is Shader).ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException($"Expected one shader for {outputName}, found {matches.Length}. " +
                    "Generated sources: " + string.Join(", ", sources.Select(source => source.name)));
            int index = matches[0].index;
            return ((Shader)Call(resource, "GetShader", index),
                (string)Call(resource, "GetShaderSource", index), matches[0].name);
        }

        static Action OverrideVfxBackLetterPass(VisualEffectAsset asset, string output, string control)
        {
            AssertAcceptanceIsolation();
            string path = AssetDatabase.GetAssetPath(asset);
            if (Path.GetFileName(path) != "TexIndexAdvanced.vfx" ||
                control is not ("shadow-caster-off" or "camera-depth-prepass-off" or "forward-output-cyan"))
                throw new InvalidOperationException("The Back Letter control requires a known TexIndexAdvanced pass contrast.");
            string input = Arg("-acceptanceVfxBackLetterPassInput");
            if (string.IsNullOrEmpty(input))
                throw new InvalidOperationException("The Back Letter control requires frozen generated shader inputs.");

            string file = control + ".shader.txt";
            var receipt = JsonUtility.FromJson<VfxBrushDepthInputs>(File.ReadAllText(Path.Combine(input, "receipt.json")));
            var record = receipt.outputs.Single(item => item.output == file);
            var (shader, original, shaderName) = ReadVfxBrushShader(ReadVfxShaderResource(path), "Back Letter");
            byte[] patched = File.ReadAllBytes(Path.Combine(input, file));
            using var hash = SHA256.Create();
            string originalHash = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(original))).Replace("-", "");
            string patchedHash = BitConverter.ToString(hash.ComputeHash(patched)).Replace("-", "");
            if (!originalHash.Equals(record.sourceSha256, StringComparison.OrdinalIgnoreCase) ||
                !patchedHash.Equals(record.sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The Back Letter source or pass contrast differs from the frozen shader inputs.");

            string log = Path.Combine(output, $"{Step}-back-letter-{control}");
            File.WriteAllText(log + "-name.txt", shaderName);
            File.WriteAllText(log + "-original.shader.txt", original);
            File.WriteAllBytes(log + "-control.shader.txt", patched);
            try
            {
                ShaderUtil.UpdateShaderAsset(shader, Encoding.UTF8.GetString(patched), true);
                if (ShaderUtil.ShaderHasError(shader))
                    throw new InvalidOperationException("The Back Letter pass contrast did not compile: " + control);
                return Restore;
            }
            catch
            {
                Restore();
                throw;
            }

            void Restore() => ShaderUtil.UpdateShaderAsset(shader, original, true);
        }

        static Action OverrideVfxBrushDepthPair(string assetPath, string output, string control, string cubeControl)
        {
            string input = Arg("-acceptanceVfxBrushDepthInput");
            if (string.IsNullOrEmpty(input))
                throw new InvalidOperationException("The brush depth control requires frozen generated shader inputs.");
            var inputs = JsonUtility.FromJson<VfxBrushDepthInputs>(File.ReadAllText(Path.Combine(input, "receipt.json")));
            string suffix = control == "explicitRasterDepth" ? "explicit-raster-depth" : "resample-fragment-depth";
            object resource = ReadVfxShaderResource(assetPath);
            var shaders = new List<(Shader shader, string original, string patched)>
            {
                Prepare("front", "Front BrushStroke", suffix),
                Prepare("back", "Back BrushStroke", suffix)
            };
            string letterMode = control == "letterRaster" ? "explicit-raster-depth" : "resample-fragment-depth";
            if (control is "letterRaster" or "letterFrontBorderFragment" or "letterAllFragment")
            {
                shaders.Add(Prepare("letter-front", "Front Letter", letterMode));
                shaders.Add(Prepare("letter-border", "Border Letter", letterMode));
            }
            if (control is "letterRaster" or "letterBackFragment" or "letterAllFragment")
                shaders.Add(Prepare("letter-back", "Back Letter", letterMode));
            if (!string.IsNullOrEmpty(cubeControl))
            {
                if (control != "letterAllFragment" || !cubeControl.All(char.IsLetterOrDigit))
                    throw new InvalidDataException("Cube contrast requires the same brush and letter depth.");
                if (cubeControl.StartsWith("current", StringComparison.Ordinal))
                {
                    for (int i = 0; i < shaders.Count; i++)
                    {
                        var variant = shaders[i];
                        const string inject = "#include \"Packages/com.alonecraft.omni/Runtime/Sharders/RadialVfxInject.hlsl\"";
                        if (!variant.patched.Contains(inject) || !variant.patched.Contains("#define USE_FLIPBOOK 1") ||
                            variant.patched.Contains("#define USE_FLIPBOOK_INTERPOLATION 1"))
                            throw new InvalidOperationException("Expected a single-frame Flipbook.");
                        variant.patched = variant.patched.Replace(inject, "#undef USE_FLIPBOOK\n" + inject + "\n#define USE_FLIPBOOK 1");
                        File.WriteAllText(Path.Combine(output, $"{Step}-current-{i}.shader.txt"), variant.patched);
                        shaders[i] = variant;
                    }
                }
                string mode = cubeControl == "currentW" ? "physicalW" : cubeControl;
                if (mode != "current")
                    foreach (string side in new[] { "A", "B" })
                        shaders.Add(Prepare("cube-" + side, "Base Cube " + side, mode));
            }
            try
            {
                foreach (var variant in shaders)
                    Apply(variant.shader, variant.patched);
                return Restore;
            }
            catch
            {
                Restore();
                throw;
            }

            (Shader shader, string original, string patched) Prepare(string part, string outputName, string mode)
            {
                string file = $"{part}-{mode}.shader.txt";
                var record = inputs.outputs.Single(item => item.output == file);
                var (shader, original, shaderName) = ReadVfxBrushShader(resource, outputName);
                string log = Path.Combine(output, $"{Step}-brush-{control}-{part}");
                File.WriteAllText(log + "-name.txt", shaderName);
                File.WriteAllText(log + "-original.shader.txt", original);
                byte[] patched = File.ReadAllBytes(Path.Combine(input, file));
                using var hash = SHA256.Create();
                // 観測済みの生成シェーダーと一致する場合だけ、対照用の差し替えを行う。
                string originalHash = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(original))).Replace("-", "");
                string patchedHash = BitConverter.ToString(hash.ComputeHash(patched)).Replace("-", "");
                if (!originalHash.Equals(record.sourceSha256, StringComparison.OrdinalIgnoreCase) ||
                    !patchedHash.Equals(record.sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Brush depth shader input differs from the captured sources: " + outputName);
                File.WriteAllBytes(log + "-control.shader.txt", patched);
                return (shader, original, Encoding.UTF8.GetString(patched));
            }

            static void Apply(Shader shader, string patched)
            {
                ShaderUtil.UpdateShaderAsset(shader, patched, true);
                if (ShaderUtil.ShaderHasError(shader))
                    throw new InvalidOperationException("The brush depth control did not compile for " + shader.name);
            }

            void Restore()
            {
                var failures = new List<Exception>();
                for (int i = shaders.Count - 1; i >= 0; i--)
                {
                    var variant = shaders[i];
                    try { ShaderUtil.UpdateShaderAsset(variant.shader, variant.original, true); }
                    catch (Exception error) { failures.Add(error); }
                }
                if (failures.Count > 0)
                    throw new AggregateException("Could not restore the VFX shader controls.", failures);
            }
        }

        static Action OverrideVfxFlipbook(VisualEffectAsset asset, string output, string control, bool radial)
        {
            AssertAcceptanceIsolation();
            string path = AssetDatabase.GetAssetPath(asset);
            bool singleFrame = control == "singleFrameClipW";
            bool pivotLeaf = control == "pivotLeafNativeClipW";
            string expectedAsset = pivotLeaf ? "PivotAttribute.vfx" : singleFrame ? "BasicTexIndex.vfx" : "FlipbookBlending.vfx";
            if (Path.GetFileName(path) != expectedAsset)
                throw new InvalidOperationException("The comparison requires the original " + expectedAsset + " asset.");
            bool solid = control is "solidQuad" or "solidRasterDepth" or "solidFragmentDepth" or "solidProductDepth";
            bool fragmentDepth = control is "solidFragmentDepth" or "texturedFragmentDepth";
            bool explicitDepth = fragmentDepth || control == "solidRasterDepth";
            if (!solid && !radial) return null;
            if (!solid && !explicitDepth && !singleFrame && !pivotLeaf && control is not ("nativeClipXY" or "nativeClipW"))
                throw new InvalidOperationException("Unknown Flipbook control: " + control);
            object resource = ReadVfxShaderResource(path);
            var include = new System.Text.RegularExpressions.Regex(@"(?m)^[ \t]*#include[^\r\n]*[/\\]RadialVfxInject\.hlsl""[^\r\n]*");
            const string projectedClip = @"
#ifndef ACCEPTANCE_FLIPBOOK_CLIP_XY
#define ACCEPTANCE_FLIPBOOK_CLIP_XY
#undef TransformPositionVFXToClip
#undef VFXTransformPositionWorldToClip
float4 AcceptanceVfxReplaceClipXY(float4 radial, float4 nativeClip)
{
    if (nativeClip.w > 0.0 && radial.w > 0.0)
    {
#ifdef ACCEPTANCE_FLIPBOOK_NATIVE_W
        // Keep the raster XY and depth, and use the original W for perspective-correct interpolation.
        radial *= nativeClip.w / radial.w;
#else
        radial.xy = nativeClip.xy * (radial.w / nativeClip.w);
#endif
    }
    return radial;
}
float4 AcceptanceVfxProjectedLocalXY(float3 positionVFX)
{
    return AcceptanceVfxReplaceClipXY(OmniVfxTransformPositionVFXToClip(positionVFX),
        TransformPositionVFXToClip(positionVFX));
}
float4 AcceptanceVfxProjectedWorldXY(float3 positionWS)
{
    return AcceptanceVfxReplaceClipXY(OmniVfxTransformPositionWorldToClip(positionWS),
        VFXTransformPositionWorldToClip(positionWS));
}
#if defined(HAVE_VFX_MODIFICATION)
float4 AcceptanceVfxProjectedGraphXY(float3 positionWS)
{
    return AcceptanceVfxReplaceClipXY(OmniVfxGraphWorldToClip(positionWS), TransformWorldToHClip(positionWS));
}
#define OmniVfxGraphWorldToClip(positionWS) AcceptanceVfxProjectedGraphXY(positionWS)
#endif
#define TransformPositionVFXToClip(positionVFX) AcceptanceVfxProjectedLocalXY(positionVFX)
#define VFXTransformPositionWorldToClip(positionWS) AcceptanceVfxProjectedWorldXY(positionWS)
#endif
";
            var active = new List<(Shader shader, string source)>();
            try
            {
                int count = (int)Call(resource, "GetShaderSourceCount");
                for (int index = 0; index < count; index++)
                {
                    if (Call(resource, "GetShader", index) is not Shader shader) continue;
                    string name = (string)Call(resource, "GetShaderSourceName", index);
                    bool motionVectors = name.Contains("Render Quad MV Blend", StringComparison.Ordinal);
                    if (pivotLeaf && !name.Contains("Leaf URP", StringComparison.Ordinal)) continue;
                    if (!pivotLeaf && !singleFrame && !motionVectors && !name.Contains("Render Quad Classic Blend", StringComparison.Ordinal)) continue;
                    string original = (string)Call(resource, "GetShaderSource", index);
                    string patched;
                    if (singleFrame)
                    {
                        if (original == null || !include.IsMatch(original) ||
                            !original.Contains("#define USE_FLIPBOOK 1", StringComparison.Ordinal) ||
                            original.Contains("#define USE_FLIPBOOK_INTERPOLATION 1", StringComparison.Ordinal)) continue;
                        // Omniの補間Wだけを元に戻し、VFX本来のフレーム選択を維持する。
                        patched = include.Replace(original, match =>
                            "#undef USE_FLIPBOOK\n" + match.Value + "\n#define USE_FLIPBOOK 1");
                    }
                    else
                    {
                        if (original == null || (radial && !include.IsMatch(original)))
                            throw new InvalidOperationException("The expected FlipbookBlending shader is missing: " + name);
                        if (pivotLeaf && (!original.Contains("#define USE_FLIPBOOK 1", StringComparison.Ordinal) ||
                            original.Contains("#define USE_FLIPBOOK_INTERPOLATION 1", StringComparison.Ordinal)))
                            throw new InvalidOperationException("The URP leaf control requires a single-frame Flipbook output.");
                        patched = explicitDepth && radial
                            ? OverrideFlipbookForwardDepth(original, fragmentDepth, solid, motionVectors)
                            : solid ? PaintVfxQuadGeometry(original, motionVectors, radial && control == "solidProductDepth") :
                            include.Replace(original, match => match.Value +
                                (pivotLeaf || control == "nativeClipW" ? "\n#define ACCEPTANCE_FLIPBOOK_NATIVE_W\n" : "") + projectedClip);
                    }
                    string log = Path.Combine(output, $"{Step}-flipbook-{control}-{index}");
                    File.WriteAllText(log + "-name.txt", name);
                    File.WriteAllText(log + "-original.shader.txt", original);
                    File.WriteAllText(log + "-control.shader.txt", patched);
                    active.Add((shader, original));
                    ShaderUtil.UpdateShaderAsset(shader, patched, true);
                    if (ShaderUtil.ShaderHasError(shader))
                        throw new InvalidOperationException($"The Flipbook control did not compile for {shader.name}.");
                }
                if (singleFrame && active.Count == 0)
                    throw new InvalidOperationException("The BasicTexIndex control found no converted single-frame Flipbook output.");
                if (pivotLeaf && active.Count != 1)
                    throw new InvalidOperationException("The PivotAttribute control must find exactly one converted URP leaf output.");
                if (!pivotLeaf && !singleFrame && active.Count != 2)
                    throw new InvalidOperationException("The control must find both FlipbookBlending outputs.");
                return Restore;
            }
            catch
            {
                Restore();
                throw;
            }

            void Restore()
            {
                foreach (var (shader, original) in active)
                    ShaderUtil.UpdateShaderAsset(shader, original, true);
            }
        }

        // 生成済みの Forward を直接置き換え、三角形の画素と色を固定したまま深度の供給元だけを変える。
        static string OverrideFlipbookForwardDepth(string source, bool recalculate, bool solid, bool motionVectors)
        {
            const string pass = "Name \"UniversalForwardOnly\"";
            int start = source.IndexOf(pass, StringComparison.Ordinal);
            int end = start < 0 ? -1 : source.IndexOf("ENDHLSL", start, StringComparison.Ordinal);
            if (end < 0 || source.LastIndexOf(pass, StringComparison.Ordinal) != start)
                throw new InvalidOperationException("The Flipbook depth control requires one UniversalForwardOnly pass.");
            string forward = source.Substring(start, end - start);
            string depth = "i.VFX_VARYING_POSCS.z";
            if (recalculate)
            {
                forward = ReplaceOnce(forward, @"struct\s+ps_input\s*\{",
                    "$0\n    float4 acceptancePhysical : TEXCOORD15;");
                forward = ReplaceOnce(forward, @"o\.VFX_VARYING_POSCS\s*=\s*TransformPositionVFXToClip\(vPos\);", @"$0
    float3 acceptanceWorld = TransformPositionVFXToWorld(vPos);
    float acceptanceNativeW = TransformWorldToHClip(acceptanceWorld).w;
    o.acceptancePhysical = float4(acceptanceWorld, 1) * (o.VFX_VARYING_POSCS.w / acceptanceNativeW);");
                depth = "OmniRadialEncodeCameraDepth(-OmniRadialCameraRelativeToView(acceptanceMapped).z, " +
                    "OmniRadialProjectedRawDepth(OmniRadialCameraRelativeToHClip(acceptanceMapped)), _RadialGlobal_LinearDepthRange)";
            }
            forward = ReplaceOnce(forward, @"bool\s+frontFace\s*:\s*SV_IsFrontFace", "$0, out float acceptanceDepth : SV_Depth");
            string output = "$0\n";
            if (recalculate)
                output += "    float3 acceptanceMapped = OmniVfxSharedWorldToCameraRelative(i.acceptancePhysical.xyz / i.acceptancePhysical.w);\n";
            output += "    acceptanceDepth = " + depth + ";\n";
            if (solid)
                output += "    o.color = " + (motionVectors ? "float4(0,0,1,1)" : "float4(1,0,0,1)") + ";\n    return o;\n";
            forward = ReplaceOnce(forward, @"\bps_output\s+o\s*=\s*\(ps_output\)\s*0\s*;", output);
            return source.Substring(0, start) + forward + source.Substring(end);

            static string ReplaceOnce(string input, string pattern, string replacement)
            {
                var anchor = new System.Text.RegularExpressions.Regex(pattern);
                if (anchor.Matches(input).Count != 1)
                    throw new InvalidOperationException("The generated Flipbook depth anchor was missing or ambiguous: " + pattern);
                return anchor.Replace(input, replacement);
            }
        }

        static string PaintVfxQuadGeometry(string source, bool motionVectors, bool requireProductDepth)
        {
            const string pass = "Name \"UniversalForwardOnly\"";
            int start = source.IndexOf(pass, StringComparison.Ordinal);
            int end = start < 0 ? -1 : source.IndexOf("ENDHLSL", start, StringComparison.Ordinal);
            var output = new System.Text.RegularExpressions.Regex(@"\bps_output\s+o\s*=\s*\(ps_output\)\s*0\s*;");
            if (end < 0 || source.LastIndexOf(pass, StringComparison.Ordinal) != start)
                throw new InvalidOperationException("The quad geometry control requires one UniversalForwardOnly pass.");
            string forward = source.Substring(start, end - start);
            if (output.Matches(forward).Count != 1)
                throw new InvalidOperationException("The quad geometry control expects one forward fragment output.");
            if (requireProductDepth)
            {
                const string resolve = "omniDepth = OmniVfxResolveFragmentDepth(";
                int depth = forward.IndexOf(resolve, StringComparison.Ordinal);
                if (!forward.Contains("omniDepth : SV_Depth", StringComparison.Ordinal) ||
                    depth < 0 || depth >= output.Match(forward).Index)
                    throw new InvalidOperationException("The color control must retain the generated product depth calculation.");
            }
            string color = motionVectors ? "float4(0,0,1,1)" : "float4(1,0,0,1)";
            string modified = output.Replace(forward, "$0\n    o.color = " + color + ";\n    return o;");
            return source.Substring(0, start) + modified + source.Substring(end);
        }

        static Action OverrideVfxLedCoverOrder(Transform exhibit, int queue)
        {
            AssertAcceptanceIsolation();
            const string coverMaterial = "M_SoundSystem_Lamp_URP";
            var cover = exhibit.GetComponentsInChildren<Renderer>().SelectMany(renderer =>
                renderer.sharedMaterials.Select((material, index) => (renderer, material, index)))
                .Single(item => item.material && item.material.name == coverMaterial);
            if (cover.material.renderQueue != (int)RenderQueue.Transparent)
                throw new InvalidOperationException("The LED cover order control expects the original transparent queue.");
            Material[] originals = cover.renderer.sharedMaterials;
            Material[] replacements = (Material[])originals.Clone();
            var temporary = new Material(cover.material) { hideFlags = HideFlags.HideAndDontSave, renderQueue = queue };
            replacements[cover.index] = temporary;
            cover.renderer.sharedMaterials = replacements;
            return () =>
            {
                if (cover.renderer) cover.renderer.sharedMaterials = originals;
                UnityEngine.Object.DestroyImmediate(temporary);
            };
        }

        static Action OverrideVfxLedDepthTest(VisualEffectAsset asset, string output,
            bool encodeAttachmentDepth, bool muteForward)
        {
            AssertAcceptanceIsolation();
            string path = AssetDatabase.GetAssetPath(asset);
            if (Path.GetFileName(path) != "MultiStripGPUEvents.vfx")
                throw new InvalidOperationException("The LED depth control requires the original MultiStripGPUEvents asset.");
            object resource = ReadVfxShaderResource(path);
            int count = (int)Call(resource, "GetShaderSourceCount");
            int index = Enumerable.Range(0, count).Single(i =>
                ((string)Call(resource, "GetShaderSourceName", i)).Contains("[Light Sound Off]", StringComparison.Ordinal)
                && Call(resource, "GetShader", i) is Shader);
            var shader = (Shader)Call(resource, "GetShader", index);
            string original = (string)Call(resource, "GetShaderSource", index);
            if (!original.Contains("RadialVfxInject.hlsl", StringComparison.Ordinal))
                throw new InvalidOperationException("The LED depth control needs the generated logarithmic VFX shader.");
            var depthTest = new System.Text.RegularExpressions.Regex(@"(?m)^[ \t]*ZTest[ \t]+LEqual\b");
            if (depthTest.Matches(original).Count != 1)
                throw new InvalidOperationException("The LED shader does not have exactly one generated LEqual pass to test.");
            const string forwardName = "Name \"UniversalForwardOnly\"";
            int forwardStart = original.IndexOf(forwardName, StringComparison.Ordinal);
            int programStart = forwardStart < 0 ? -1 : original.IndexOf("HLSLPROGRAM", forwardStart, StringComparison.Ordinal);
            int programEnd = programStart < 0 ? -1 : original.IndexOf("ENDHLSL", programStart, StringComparison.Ordinal);
            if (programEnd < 0 || original.LastIndexOf(forwardName, StringComparison.Ordinal) != forwardStart)
                throw new InvalidOperationException("The LED depth control expects one UniversalForwardOnly program.");
            string program = original.Substring(programStart, programEnd - programStart);
            var initialize = new System.Text.RegularExpressions.Regex(@"\bps_output\s+o\s*=\s*\(ps_output\)\s*0\s*;");
            if (muteForward)
            {
                if (initialize.Matches(program).Count != 1)
                    throw new InvalidOperationException("The LED visibility control expects one particle fragment output.");
                // An additive pass with zero color and zero alpha has no visible contribution.
                program = initialize.Replace(program, "$0\n    return o;");
            }
            else if (encodeAttachmentDepth)
            {
                // Encode the interpolated depth in the same buffer format as the opaque speaker.
                // Keep the shader's authored ZTest and its existing projection, blending and color.
                var pixelOutput = new System.Text.RegularExpressions.Regex(@"\bstruct\s+ps_output\s*\{");
                if (pixelOutput.Matches(program).Count != 1 || initialize.Matches(program).Count != 1)
                    throw new InvalidOperationException("The LED attachment depth control expects one particle fragment output.");
                program = pixelOutput.Replace(program, "$0\n    float omniLedDepth : SV_Depth;");
                program = initialize.Replace(program, "$0\n" +
                    "    float ledRawDepth = i.VFX_VARYING_POSCS.z;\n" +
                    "    o.omniLedDepth = ledRawDepth;\n" +
                    "    if (_RadialGlobal_LinearDepthRange.w > 0.0f)\n" +
                    "    {\n" +
                    "        float4x4 ledProjection = OmniRadialRasterProjection(UNITY_MATRIX_P);\n" +
                    "        float ledEyeDepth = OmniRadialDecodePerspectiveEyeDepth(ledRawDepth, ledProjection[2]);\n" +
                    "        o.omniLedDepth = OmniRadialEncodeLinearEyeDepth(ledEyeDepth, _RadialGlobal_LinearDepthRange);\n" +
                    "    }");
            }
            else program = "ZTest Always\n            " + program;
            string diagnostic = original.Substring(0, programStart) + program + original.Substring(programEnd);
            File.WriteAllText(Path.Combine(output, Step + "-led-shader-name.txt"),
                (string)Call(resource, "GetShaderSourceName", index));
            File.WriteAllText(Path.Combine(output, Step + "-led-original.shader.txt"), original);
            File.WriteAllText(Path.Combine(output, Step + "-led-depth-control.shader.txt"), diagnostic);
            try
            {
                ShaderUtil.UpdateShaderAsset(shader, diagnostic, true);
                if (ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("The LED depth control did not compile.");
            }
            catch
            {
                ShaderUtil.UpdateShaderAsset(shader, original, true);
                throw;
            }
            return () => ShaderUtil.UpdateShaderAsset(shader, original, true);
        }

        static Action AddVfxDecalFeature(UniversalAdditionalCameraData camera, out string rendererPath)
        {
            if (!camera || UniversalRenderPipeline.asset is not UniversalRenderPipelineAsset pipeline)
                throw new InvalidOperationException("The VFX decal control needs an active Universal Renderer.");
            var pipelineSettings = new SerializedObject(pipeline);
            int index = new SerializedObject(camera).FindProperty("m_RendererIndex").intValue;
            if (index < 0) index = pipelineSettings.FindProperty("m_DefaultRendererIndex").intValue;
            var renderers = pipelineSettings.FindProperty("m_RendererDataList");
            if (index < 0 || index >= renderers.arraySize ||
                renderers.GetArrayElementAtIndex(index).objectReferenceValue is not UniversalRendererData renderer)
                throw new InvalidOperationException("The VFX decal control could not resolve the camera's Universal Renderer.");
            if (renderer.rendererFeatures.Any(feature => feature is DecalRendererFeature))
                throw new InvalidOperationException("The VFX decal control expects a renderer with no existing decal feature.");
            rendererPath = AssetDatabase.GetAssetPath(renderer);
            var feature = ScriptableObject.CreateInstance<DecalRendererFeature>();
            feature.hideFlags = HideFlags.HideAndDontSave;
            feature.SetActive(true);
            renderer.rendererFeatures.Add(feature);
            renderer.SetDirty();
            return () =>
            {
                renderer.rendererFeatures.Remove(feature);
                renderer.SetDirty();
                try { if (camera) _ = camera.scriptableRenderer; }
                finally { UnityEngine.Object.DestroyImmediate(feature); }
            };
        }

        static void ObserveVfxBatch(Scene scene, bool radial, string batchPath)
        {
            var batch = JsonUtility.FromJson<VfxBatch>(File.ReadAllText(batchPath));
            if (batch.targets == null || batch.targets.Select(entry => entry.slot).Distinct().Count() != batch.targets.Length ||
                batch.targets.Any(entry => entry.slot < 0 || string.IsNullOrWhiteSpace(entry.id) ||
                    entry.frames == null || entry.frames.Length == 0 || entry.frames.Any(frame => frame == 0) ||
                    entry.frames.Distinct().Count() != entry.frames.Length ||
                    !float.IsFinite(entry.fieldOfView) || entry.fieldOfView < 0f || entry.fieldOfView >= 180f))
                throw new InvalidDataException("Invalid VFX batch targets.");
            bool depthSeries = batch.targets.Length > 1 &&
                batch.targets.All(entry => entry.id == batch.targets[0].id && entry.freezeScene &&
                    !entry.activateInactive && entry.frames.Length == 1 && entry.frames[0] == batch.targets[0].frames[0]) &&
                (batch.targets.Any(entry => entry.brushStrokeControl is "cameraRasterDepth" or "cameraImplicitDepth") ||
                    (batch.targets[0].frames[0] == 60 && batch.targets.Any(entry => entry.brushStrokeControl == "letterAllFragment")));
            bool previousCaptureSucceeded = false;
            int slot = 0, attempt = 0;
            Next();

            void Next()
            {
                if (CurrentPlan() == null) return;
                if (slot >= batch.targets.Length)
                {
                    Advance();
                    return;
                }
                var entry = batch.targets[slot];
                entry.reusePausedSimulation = depthSeries && previousCaptureSucceeded;
                uint frames = entry.frames[attempt];
                string directory = Path.Combine(Output, "vx", entry.slot.ToString("D2"), frames.ToString());
                Directory.CreateDirectory(directory);
                // Individual captures release their render hooks before reporting a timeout and advancing.
                SessionState.EraseFloat(DeadlineKey);
                GameObject activated = null;
                Renderer activatedRenderer = null;
                bool previousRendererEnabled = false;
                try
                {
                    if (entry.activateInactive)
                    {
                        var effect = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<VisualEffect>(true))
                            .Single(value => GlobalObjectId.GetGlobalObjectIdSlow(value).ToString() == entry.id);
                        if (!effect.enabled || effect.gameObject.activeSelf ||
                            (effect.transform.parent && !effect.transform.parent.gameObject.activeInHierarchy))
                            throw new InvalidOperationException("The requested VFX must be disabled on its own GameObject.");
                        activated = effect.gameObject;
                        activatedRenderer = effect.GetComponent<Renderer>();
                        if (!activatedRenderer) throw new InvalidOperationException("The requested VFX has no renderer.");
                        previousRendererEnabled = activatedRenderer.enabled;
                        activatedRenderer.enabled = true;
                        activated.SetActive(true);
                    }
                    ObserveVfx(scene, radial, entry, frames, directory, Complete);
                }
                catch (Exception error) { Complete(error); }

                void Complete(Exception error)
                {
                    previousCaptureSucceeded = error == null;
                    if (activatedRenderer) activatedRenderer.enabled = previousRendererEnabled;
                    if (activated) activated.SetActive(false);
                    if (error != null) Debug.LogWarning($"[VFX-CAPTURE] {entry.id} {frames}: {error.Message}");
                    string done = Path.Combine(directory, Step + ".done");
                    File.WriteAllText(done + ".tmp", error?.ToString() ?? "");
                    File.Move(done + ".tmp", done);
                    if (Step is not ("baseline" or "installed") || attempt + 1 == entry.frames.Length)
                    {
                        MoveNext(true);
                        return;
                    }

                    string decision = Path.Combine(directory, Step + ".accepted");
                    SessionState.SetFloat(DeadlineKey, (float)(EditorApplication.timeSinceStartup + CaptureTimeoutSeconds));
                    EditorApplication.update += WaitForScore;
                    void WaitForScore()
                    {
                        if (CurrentPlan() == null) { EditorApplication.update -= WaitForScore; return; }
                        if (!File.Exists(decision)) return;
                        string verdict;
                        try
                        {
                            using var stream = File.Open(decision, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                            using var reader = new StreamReader(stream);
                            verdict = reader.ReadToEnd();
                        }
                        catch (IOException readError) when ((readError.HResult & 0xffff) is 32 or 33 ||
                            readError.Message.Contains("Sharing violation", StringComparison.OrdinalIgnoreCase))
                        {
                            // Keep the callback registered while Windows briefly holds the published decision file.
                            return;
                        }
                        catch (Exception readError)
                        {
                            EditorApplication.update -= WaitForScore;
                            Finish(readError);
                            return;
                        }
                        EditorApplication.update -= WaitForScore;
                        if (verdict is not ("yes" or "no" or "reload"))
                        {
                            Finish(new InvalidDataException("Unexpected VFX standard capture decision: " + decision));
                            return;
                        }
                        if (verdict != "reload")
                        {
                            MoveNext(verdict == "yes");
                            return;
                        }
                        try
                        {
                            var reload = EditorSceneManager.LoadSceneAsyncInPlayMode(scene.path,
                                new LoadSceneParameters(LoadSceneMode.Single));
                            reload.completed += _ =>
                            {
                                scene = SceneManager.GetActiveScene();
                                MoveNext(false);
                            };
                        }
                        catch (Exception reloadError) { Finish(reloadError); }
                    }
                }

                void MoveNext(bool completed)
                {
                    if (completed) { slot++; attempt = 0; }
                    else attempt++;
                    EditorApplication.delayCall += Next;
                }
            }
        }

        static void ObserveVfx(Scene scene, bool expectedRadial, VfxBatchTarget batch = null,
            uint batchFrames = 0, string captureOutput = null, Action<Exception> onComplete = null)
        {
            string cameraName = Arg("-acceptanceVfxCamera");
            var camera = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>())
                .Single(value => value.isActiveAndEnabled && value.cameraType == CameraType.Game &&
                    (cameraName == null || value.name == cameraName));
            const uint defaultFrames = 60;
            uint simulationFrames = defaultFrames;
            string framesArgument = Arg("-acceptanceVfxFrames");
            if (framesArgument != null && (!uint.TryParse(framesArgument, out simulationFrames) || simulationFrames == 0))
                throw new InvalidOperationException("The VFX simulation requires a positive frame count.");
            if (batch != null) simulationFrames = batchFrames;
            captureOutput ??= Output;
            float simulationSeconds = simulationFrames / 60f;
            var arguments = Environment.GetCommandLineArgs();
            bool adjacentControls = Step == "baseline" && arguments.Contains("-acceptanceVfxAdjacentFrames");
            camera.TryGetComponent<UniversalAdditionalCameraData>(out var cameraData);
            bool usesTaa = cameraData && cameraData.antialiasing == AntialiasingMode.TemporalAntiAliasing;
            bool diagnosticAlignTaa = adjacentControls && arguments.Contains("-acceptanceVfxAlignTaa");
            if (diagnosticAlignTaa && !usesTaa)
                throw new InvalidOperationException("The TAA diagnostic requires the authored temporal antialiasing mode.");
            bool alignTaa = usesTaa && (!adjacentControls || diagnosticAlignTaa);
            var previousTaaSettings = alignTaa ? cameraData.taaSettings : default;
            bool radial = camera.GetComponents<Behaviour>().Any(value => value && value.isActiveAndEnabled &&
                value.GetType().FullName == "Omni.RadialCamera");
            if (radial != expectedRadial) throw new InvalidOperationException("The VFX camera is in an unexpected rendering mode.");
            float authoredNear = camera.nearClipPlane;
            float logicalNear = authoredNear;
            if (radial)
            {
                var radialDriver = camera.GetComponents<Behaviour>().Single(value => value && value.isActiveAndEnabled &&
                    value.GetType().FullName == "Omni.RadialCamera");
                object effectiveNear = radialDriver.GetType().GetProperty("EffectiveNearClip")?.GetValue(radialDriver);
                var toFloat = effectiveNear?.GetType().GetMethod("TryToFloat", new[] { typeof(float).MakeByRefType() });
                object[] nearArgs = { 0f };
                if (toFloat == null || !(bool)toFloat.Invoke(effectiveNear, nearArgs))
                    throw new InvalidOperationException("Could not observe the logical Near of the VFX camera.");
                logicalNear = (float)nearArgs[0];
            }
            var effects = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<VisualEffect>())
                .Where(value => value.isActiveAndEnabled && value.visualEffectAsset).ToArray();
            if (effects.Length == 0) throw new InvalidOperationException("The VFX scene has no active graphs.");
            var identities = effects.Select(effect => GlobalObjectId.GetGlobalObjectIdSlow(effect).ToString()).ToArray();
            string targetId = batch?.id ?? Arg("-acceptanceVfxTarget");
            MonoBehaviour cameraMotion = null;
            if (targetId != null && (batch?.fixedCamera == true || arguments.Contains("-acceptanceVfxFixedCamera")))
            {
                cameraMotion = camera.GetComponentsInParent<MonoBehaviour>()
                    .SingleOrDefault(component => component && component.GetType().FullName == "Klak.Motion.BrownianMotion");
                if (!cameraMotion || !cameraMotion.enabled)
                    throw new InvalidOperationException("The expected camera motion component was not active.");
            }
            int targetIndex = targetId == null ? -1 : Array.IndexOf(identities, targetId);
            if (targetId != null && (targetIndex < 0 || Array.LastIndexOf(identities, targetId) != targetIndex))
                throw new InvalidOperationException("The requested VFX target is missing or ambiguous: " + targetId);
            var measuredEffects = targetIndex < 0 ? effects : new[] { effects[targetIndex] };
            var renderers = measuredEffects.Select(value => value.GetComponent<Renderer>())
                .Where(value => value && value.enabled && !value.forceRenderingOff).Distinct().ToArray();
            if (renderers.Length == 0) throw new InvalidOperationException("The VFX scene has no visible graph renderers.");
            string displayName = null;
            Transform exhibit = null;
            VfxCameraView authoredView = null;
            float previousFieldOfView = camera.fieldOfView;
            float previousTimeScale = Time.timeScale;
            var animators = Array.Empty<Animator>();
            float[] previousAnimatorSpeeds = Array.Empty<float>();
            if (targetIndex >= 0 && scene.path == VfxLearningScene)
            {
                var showcase = FindFocusShowcase(scene, allowDisabled: batch != null);
                if (!showcase)
                    throw new InvalidOperationException("The VFX scene has no active Focus showcase.");
                var displays = FocusDisplays(showcase, camera);
                var display = displays.Single(value => measuredEffects[0].transform.IsChildOf(value.transform));
                exhibit = display.transform;
                var viewpoint = FocusViewPoint(display);
                showcase.enabled = false;
                // Disabling the component does not stop an already scheduled camera transition.
                showcase.StopAllCoroutines();
                camera.transform.SetPositionAndRotation(viewpoint.position, viewpoint.rotation);
                displayName = display.name;
                if (batch?.freezeScene == true)
                {
                    animators = display.GetComponentsInChildren<Animator>()
                        .Where(animator => animator.isActiveAndEnabled && animator.runtimeAnimatorController).ToArray();
                    previousAnimatorSpeeds = animators.Select(animator => animator.speed).ToArray();
                }
            }
            if (cameraMotion) cameraMotion.enabled = false;
            if (batch != null && batch.fieldOfView > 0f) camera.fieldOfView = batch.fieldOfView;
            if (displayName != null) authoredView = new VfxCameraView(camera, authoredNear, logicalNear);
            bool simulationPending = batch != null || arguments.Contains("-acceptanceVfxSimulateAfterCamera");
            if (!simulationPending) SubmitSimulation();
            var previousTarget = camera.targetTexture;
            var target = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGB32);
            target.Create();
            camera.targetTexture = target;
            var clock = SampleCaptureClock.Begin(camera, simulationSeconds);
            string file = AssetDatabase.AssetPathToGUID(scene.path) + "-0.png";
            int startFrame = Time.frameCount, lastFrame = -1, phase = 0;
            var captureStages = adjacentControls
                ? new[] { Step, Step + "-vfx-shown-repeat", Step + "-vfx-hidden", Step + "-vfx-hidden-repeat", Step + "-vfx-restored" }
                // VFX draw visibility reaches the camera one rendered frame after the renderer is re-enabled.
                : new[] { Step, Step + "-vfx-shown-repeat", Step + "-vfx-hidden", Step + "-vfx-hidden-repeat",
                    Step + "-vfx-restored-transition", Step + "-vfx-restored" };
            var visibleByPhase = adjacentControls ? new[] { true, true, false, false, true } : new[] { true, true, false, false, true, true };
            if (adjacentControls && arguments.Contains("-acceptanceVfxRestoreFrames"))
            {
                captureStages = captureStages.Append(Step + "-vfx-restored-next").Append(Step + "-vfx-restored-following").ToArray();
                visibleByPhase = visibleByPhase.Append(true).Append(true).ToArray();
            }
            var frameParticleCounts = new long[captureStages.Length];
            var particleSystemNames = new List<string>();
            if (targetIndex >= 0) measuredEffects[0].GetParticleSystemNames(particleSystemNames);
            particleSystemNames.Sort(StringComparer.Ordinal);
            var particleSystemFrames = particleSystemNames.Count == 0 ? null : new VfxParticleSystemFrame[captureStages.Length];
            var frameViews = targetId == null ? null : new VfxCameraView[captureStages.Length];
            var poses = animators.Length == 0 ? null : new string[captureStages.Length];
            var bones = animators.SelectMany(animator => animator.GetComponentsInChildren<SkinnedMeshRenderer>())
                .SelectMany(renderer => renderer.bones).Where(bone => bone).Distinct().ToArray();
            var captureTimings = new List<SampleCaptureTiming>();
            VfxGraphObservation[] graphs = null;
            Exception renderError = null;
            double exhibitDeadline = EditorApplication.timeSinceStartup + CaptureTimeoutSeconds;
            bool firstCameraBegin = true;
            bool firstCameraEnd = true;
            int completedCameraFrame = -1;
            int poseSampledAfterFrame = -1;
            Action removeDecalFeature = null;
            Action restoreLedControl = null;
            Action restoreFlipbookControl = null;
            Action restoreBrushControl = null;
            Action restoreMutedOutput = null;
            SkinnedMeshRenderer skinnedActor = null;
            ShadowCastingMode originalActorShadows = default;
            int temporaryLedCoverQueue = 0;
            string temporaryDecalRenderer = null;
            try
            {
                if (batch?.suppressActorShadows == true)
                {
                    AssertAcceptanceIsolation();
                    if (!exhibit || !batch.freezeScene || measuredEffects[0].visualEffectAsset.name != "SampleSkinnedMesh")
                        throw new InvalidOperationException("The actor shadow control requires the fixed SampleSkinnedMesh exhibit.");
                    var actor = measuredEffects[0].GetSkinnedMeshRenderer("SkinnedMeshRenderer");
                    if (!actor || !actor.transform.IsChildOf(exhibit) || !actor.enabled || !actor.gameObject.activeInHierarchy ||
                        !actor.sharedMesh || actor.shadowCastingMode == ShadowCastingMode.Off ||
                        actor.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
                        throw new InvalidOperationException("The VFX source mesh is not an active shadow caster in this exhibit.");
                    skinnedActor = actor;
                    originalActorShadows = actor.shadowCastingMode;
                    actor.shadowCastingMode = ShadowCastingMode.Off;
                }
                if (batch?.enableDecalFeature == true)
                    removeDecalFeature = AddVfxDecalFeature(cameraData, out temporaryDecalRenderer);
                if (radial && batch?.flipbookNativeClipXY == true)
                    restoreFlipbookControl = OverrideVfxFlipbook(measuredEffects[0].visualEffectAsset, captureOutput, "nativeClipXY", radial);
                if (!string.IsNullOrEmpty(batch?.flipbookGeometryControl))
                    restoreFlipbookControl = OverrideVfxFlipbook(measuredEffects[0].visualEffectAsset, captureOutput,
                        batch.flipbookGeometryControl, radial);
                if (batch?.recordGeneratedVfx == true || batch?.brushStrokeControl == "fragmentWarpDepth")
                {
                    AssertAcceptanceIsolation();
                    string graphPath = AssetDatabase.GetAssetPath(measuredEffects[0].visualEffectAsset);
                    var resource = ReadVfxShaderResource(graphPath);
                    var bindings = new StringBuilder();
                    bindings.AppendLine($"{AssetDatabase.AssetPathToGUID(scene.path)}\t{batch.id}\t{AssetDatabase.AssetPathToGUID(graphPath)}\t{graphPath}");
                    using var sha = SHA256.Create();
                    foreach (string dependency in AssetDatabase.GetDependencies(graphPath).OrderBy(value => value, StringComparer.Ordinal))
                    {
                        if (dependency != graphPath && (!dependency.StartsWith("Assets/", StringComparison.Ordinal) ||
                            !dependency.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))) continue;
                        bindings.AppendLine($"{AssetDatabase.AssetPathToGUID(dependency)}\t{dependency}\t{BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(dependency)))}");
                    }
                    if (batch.recordGeneratedVfx)
                    {
                        var materials = AssetDatabase.LoadAllAssetsAtPath(graphPath).OfType<Material>()
                            .Concat(measuredEffects[0].GetComponent<Renderer>().sharedMaterials)
                            .Where(material => material && material.shader).Distinct().OrderBy(material => material.name, StringComparer.Ordinal);
                        int materialIndex = 0;
                        foreach (var material in materials)
                        {
                            string[] passes = Enumerable.Range(0, material.passCount).Select(material.GetPassName).ToArray();
                            bindings.AppendLine($"material\t{material.name}\t{material.shader.name}\t{material.renderQueue}\t" +
                                string.Join(",", material.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal)) + "\t" +
                                string.Join(",", passes.Select(pass => pass + "=" + material.GetShaderPassEnabled(pass))));
                            File.WriteAllText(Path.Combine(captureOutput, $"{Step}-material-{materialIndex++}.json"),
                                EditorJsonUtility.ToJson(material, true));
                        }
                    }
                    int count = (int)Call(resource, "GetShaderSourceCount");
                    for (int index = 0; index < count; ++index)
                    {
                        if (Call(resource, "GetShader", index) is not Shader shader) continue;
                        LogVfxCapture($"output {index}: {Call(resource, "GetShaderSourceName", index)}");
                        bindings.AppendLine($"{index}\t{shader.name}\t{shader.renderQueue}\t{shader.passCount}\t" +
                            string.Join(",", shader.keywordSpace.keywordNames.OrderBy(k => k, StringComparer.Ordinal)));
                        File.WriteAllText(Path.Combine(captureOutput, $"{Step}-output-{index}.shader.txt"),
                            (string)Call(resource, "GetShaderSource", index));
                    }
                    File.WriteAllText(Path.Combine(captureOutput, $"{Step}-bindings.tsv"), bindings.ToString());
                }
                if (!string.IsNullOrEmpty(batch?.brushStrokeControl))
                    restoreBrushControl = OverrideVfxBrushStroke(measuredEffects[0].visualEffectAsset, captureOutput,
                        batch.brushStrokeControl, radial, batch.cubeControl);
                if (!string.IsNullOrEmpty(batch?.mutedVfxOutput))
                {
                    AssertAcceptanceIsolation();
                    string assetPath = AssetDatabase.GetAssetPath(measuredEffects[0].visualEffectAsset);
                    if (Path.GetFileName(assetPath) != "TexIndexAdvanced.vfx" ||
                        batch.mutedVfxOutput is not ("Front Letter" or "Back Letter" or "Border Letter" or "lighting Fonts"))
                        throw new InvalidOperationException("The letter control requires a known TexIndexAdvanced output.");
                    restoreMutedOutput = OverrideVfxOutput(assetPath, captureOutput, batch.mutedVfxOutput,
                        "mute-" + batch.mutedVfxOutput.Replace(' ', '-'), radial);
                }
                if (radial && !string.IsNullOrEmpty(batch?.backLetterPassControl))
                {
                    if (restoreMutedOutput != null)
                        throw new InvalidOperationException("Only one letter output control may be active at once.");
                    restoreMutedOutput = OverrideVfxBackLetterPass(measuredEffects[0].visualEffectAsset, captureOutput,
                        batch.backLetterPassControl);
                }
                if (radial && (batch?.compareLedDepthTest == true || batch?.encodeLedAttachmentDepth == true ||
                    batch?.muteLedForward == true))
                    restoreLedControl = OverrideVfxLedDepthTest(measuredEffects[0].visualEffectAsset, captureOutput,
                        batch.encodeLedAttachmentDepth, batch.muteLedForward);
                if (radial && (batch?.ledCoverFirst == true || batch?.ledCoverLast == true))
                {
                    if (!exhibit || measuredEffects[0].visualEffectAsset.name != "MultiStripGPUEvents")
                        throw new InvalidOperationException("The LED cover order control needs the original speaker.");
                    temporaryLedCoverQueue = (int)RenderQueue.Transparent + (batch.ledCoverFirst ? -1 : 1);
                    restoreLedControl = OverrideVfxLedCoverOrder(exhibit, temporaryLedCoverQueue);
                }
            }
            catch (Exception error) { Stop(error); return; }
            Application.logMessageReceived += LogError;
            RenderPipelineManager.beginCameraRendering += BeginCameraFrame;
            RenderPipelineManager.endCameraRendering += CaptureFrame;
            EditorApplication.update += PumpFrames;

            void LogError(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Assert or LogType.Exception)
                    renderError ??= new InvalidOperationException(message + "\n" + stack);
            }

            void PumpFrames()
            {
                if (!EditorApplication.isPlaying || CurrentPlan() == null) Stop(null, complete: false);
                else if (renderError != null) Stop(renderError);
                else if (batch != null && EditorApplication.timeSinceStartup > exhibitDeadline)
                    Stop(new TimeoutException($"VFX capture stopped after {phase}/{captureStages.Length} camera frames."));
                else
                {
                    if (simulationPending && !firstCameraEnd)
                    {
                        try
                        {
                            if (batch?.freezeScene == true && poseSampledAfterFrame < 0)
                            {
                                FreezeSceneAtCaptureTime();
                                // VFX reads the skinned mesh on the GPU. Render the sampled pose once before simulation.
                                poseSampledAfterFrame = completedCameraFrame;
                            }
                            if (completedCameraFrame > poseSampledAfterFrame)
                            {
                                LogVfxCapture($"focused-view-before-simulation culled={measuredEffects.Count(effect => effect.culled)}");
                                SubmitSimulation();
                                startFrame = Time.frameCount;
                                simulationPending = false;
                            }
                        }
                        catch (Exception error)
                        {
                            Stop(error);
                            return;
                        }
                    }
                    EditorApplication.QueuePlayerLoopUpdate();
                }
            }

            void FreezeSceneAtCaptureTime()
            {
                Time.timeScale = 0f;
                foreach (var animator in animators)
                {
                    animator.speed = 1f;
                    animator.Rebind();
                    animator.Update(0f);
                    animator.Update(simulationSeconds);
                    animator.speed = 0f;
                }
            }

            void SubmitSimulation()
            {
                if (batch?.reusePausedSimulation == true)
                {
                    var effect = effects[targetIndex];
                    if (!effect.pause || effect.resetSeedOnPlay ||
                        effect.startSeed != SamplePlayerAcceptance.FixedVfxSeed(targetIndex))
                        throw new InvalidOperationException("Depth series lost its paused VFX state.");
                    LogVfxCapture("simulation-reused");
                    return;
                }
                LogVfxCapture($"simulation-start graphs={effects.Length}");
                SamplePlayerAcceptance.PrepareFixedVfx(effects, simulationFrames);
                LogVfxCapture("simulation-submitted");
            }

            string ObserveAnimatorPose()
            {
                var pose = new StringBuilder();
                foreach (var animator in animators)
                {
                    for (int layer = 0; layer < animator.layerCount; layer++)
                    {
                        var state = animator.GetCurrentAnimatorStateInfo(layer);
                        pose.Append(FormattableString.Invariant($"{state.fullPathHash};{state.normalizedTime:F5};"));
                    }
                }
                foreach (var bone in bones)
                {
                    var p = bone.localPosition;
                    var q = bone.localRotation;
                    var s = bone.localScale;
                    pose.Append(FormattableString.Invariant($"{p.x:F5};{p.y:F5};{p.z:F5};{q.x:F5};{q.y:F5};{q.z:F5};{q.w:F5};{s.x:F5};{s.y:F5};{s.z:F5};"));
                }
                using var hash = SHA256.Create();
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(pose.ToString())));
            }

            void BeginCameraFrame(ScriptableRenderContext _, Camera rendering)
            {
                if (rendering != camera) return;
                if (firstCameraBegin)
                {
                    firstCameraBegin = false;
                    LogVfxCapture($"first-camera-begin frame={Time.frameCount}");
                }
                if (alignTaa && Time.frameCount != lastFrame && Time.frameCount - startFrame >= 12)
                    cameraData.resetHistory = true;
                if (frameViews != null && phase < frameViews.Length && Time.frameCount != lastFrame && Time.frameCount - startFrame >= 12)
                    frameViews[phase] = new VfxCameraView(rendering, authoredNear, logicalNear);
            }

            void CaptureFrame(ScriptableRenderContext _, Camera rendered)
            {
                if (rendered != camera) return;
                completedCameraFrame = Time.frameCount;
                if (firstCameraEnd)
                {
                    firstCameraEnd = false;
                    LogVfxCapture($"first-camera-end frame={Time.frameCount}");
                }
                if (simulationPending || Time.frameCount == lastFrame || Time.frameCount - startFrame < 12) return;
                lastFrame = Time.frameCount;
                try
                {
                    if (renderError != null) throw renderError;
                    frameParticleCounts[phase] = measuredEffects.Sum(value => (long)value.aliveParticleCount);
                    if (particleSystemFrames != null)
                        particleSystemFrames[phase] = new VfxParticleSystemFrame
                        {
                            alive = particleSystemNames.Select(system => (long)measuredEffects[0].GetParticleSystemInfo(system).aliveCount).ToArray()
                        };
                    if (poses != null) poses[phase] = ObserveAnimatorPose();
                    if (phase == 0 && frameParticleCounts[phase] == 0 && batch == null)
                        throw new InvalidOperationException("The fixed VFX simulation produced no live particles.");
                    if (phase == 0)
                    {
                        graphs = effects.Select((effect, index) => new VfxGraphObservation
                        {
                            id = identities[index], objectName = effect.name, asset = effect.visualEffectAsset.name,
                            seed = effect.startSeed, aliveParticles = effect.aliveParticleCount
                        }).ToArray();
                    }
                    captureTimings.Add(clock.Receipt(captureStages[phase], file, 1));
                    WriteFrame(target, captureStages[phase], file, captureOutput);
                    LogVfxCapture($"capture-written name={captureStages[phase]} frame={lastFrame} particles={frameParticleCounts[phase]}");
                    if (++phase < captureStages.Length)
                    {
                        foreach (var renderer in renderers) renderer.forceRenderingOff = !visibleByPhase[phase];
                        return;
                    }
                    if (renderError != null) throw renderError;
                    string assetPath = targetIndex < 0 ? null : AssetDatabase.GetAssetPath(measuredEffects[0].visualEffectAsset);
                    string[] shaderGraphs = string.IsNullOrEmpty(assetPath) ? Array.Empty<string>() :
                        AssetDatabase.GetDependencies(assetPath, false)
                            .Where(path => path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase)).ToArray();
                    var receipt = new VfxReceipt { scene = scene.path, camera = camera.name, targetId = targetId,
                        display = displayName, authoredView = authoredView,
                        visualEffectAssetPath = assetPath, shaderGraphDependencies = shaderGraphs,
                        graphCount = measuredEffects.Length, targetSeed = targetIndex < 0 ? 0 : graphs[targetIndex].seed,
                        aliveParticles = frameParticleCounts[0], simulationSeconds = simulationSeconds,
                        simulationFrames = simulationFrames, radial = radial, capturedCameraFrames = phase,
                        frameParticleCounts = frameParticleCounts, frameViews = frameViews, taaHistoryReset = alignTaa,
                        usesTemporalAntialiasing = usesTaa, frozenSceneClock = batch?.freezeScene == true,
                        temporaryDecalRenderer = temporaryDecalRenderer,
                        temporaryLedCoverQueue = temporaryLedCoverQueue,
                        actorMesh = skinnedActor ? skinnedActor.sharedMesh.name : null,
                        actorShadowCastingMode = skinnedActor ? skinnedActor.shadowCastingMode.ToString() : null,
                        sampledAnimators = animators.Length, temporarilyActivated = batch?.activateInactive == true,
                        animatorPoseHashes = poses, particleSystemNames = particleSystemNames.ToArray(),
                        particleSystemFrames = particleSystemFrames, graphs = graphs };
                    File.WriteAllText(Path.Combine(captureOutput, Step + "-vfx.json"), JsonUtility.ToJson(receipt, true));
                    if (batch == null) SaveCaptureTimings(scene.path, captureTimings);
                    else
                    {
                        var report = JsonUtility.FromJson<Report>(File.ReadAllText(Path.Combine(Output, Step + ".json")));
                        var record = report.scenes.Single(row => row.path == scene.path);
                        record.captures.Clear();
                        record.captures.Add(Path.Combine(captureOutput, "captures", Step, file));
                        record.fixedTimeCaptures.AddRange(captureTimings);
                        report.scenes = report.scenes.Where(row => row.path == scene.path).ToList();
                        File.WriteAllText(Path.Combine(captureOutput, Step + ".json"), JsonUtility.ToJson(report, true));
                    }
                    Stop(null);
                }
                catch (Exception error) { Stop(error); }
            }

            void Stop(Exception error, bool complete = true)
            {
                Application.logMessageReceived -= LogError;
                RenderPipelineManager.beginCameraRendering -= BeginCameraFrame;
                RenderPipelineManager.endCameraRendering -= CaptureFrame;
                EditorApplication.update -= PumpFrames;
                EditorApplication.delayCall += () =>
                {
                    try
                    {
                        foreach (var renderer in renderers) if (renderer) renderer.forceRenderingOff = false;
                        if (skinnedActor) skinnedActor.shadowCastingMode = originalActorShadows;
                        if (camera)
                        {
                            camera.targetTexture = previousTarget;
                            if (batch != null && batch.fieldOfView > 0f) camera.fieldOfView = previousFieldOfView;
                        }
                        if (cameraMotion && batch?.fixedCamera == true) cameraMotion.enabled = true;
                        if (batch?.freezeScene == true)
                        {
                            Time.timeScale = previousTimeScale;
                            for (int index = 0; index < animators.Length; index++)
                                if (animators[index]) animators[index].speed = previousAnimatorSpeeds[index];
                        }
                        if (alignTaa && cameraData) cameraData.taaSettings = previousTaaSettings;
                        ((IDisposable)clock).Dispose();
                        target.Release();
                        UnityEngine.Object.DestroyImmediate(target);
                        removeDecalFeature?.Invoke();
                        restoreLedControl?.Invoke();
                        restoreFlipbookControl?.Invoke();
                        try { restoreMutedOutput?.Invoke(); }
                        finally { restoreBrushControl?.Invoke(); }
                        if (!complete) return;
                        if (onComplete != null) onComplete(error);
                        else if (error != null) Finish(error);
                        else Advance();
                    }
                    catch (Exception cleanupError) { Finish(cleanupError); }
                };
            }
        }

        static void WriteFrame(RenderTexture texture, string stage, string file, string output = null)
        {
            var active = RenderTexture.active;
            var pixels = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = texture;
                pixels.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                pixels.Apply();
                string directory = Path.Combine(output ?? Output, "captures", stage);
                string path = Path.Combine(directory, file);
                WriteCaptureFile(path, pixels.EncodeToPNG());
                Debug.Log("[SAMPLE-PLAY-FRAME] " + path);
            }
            finally
            {
                RenderTexture.active = active;
                UnityEngine.Object.DestroyImmediate(pixels);
            }
        }

        sealed class Observation
        {
            readonly Camera main, trailCamera;
            readonly RenderTexture target, trailMap, previousTarget;
            readonly ScriptableRendererFeature feature;
            readonly FieldInfo historyHandle;
            readonly ParticleSystem particles;
            readonly Animator animator;
            readonly AnimationClip clip;
            readonly Renderer writer;
            readonly SampleCaptureClock clock;
            readonly List<SampleCaptureTiming> captureTimings = new();
            readonly string file;
            readonly bool isTrail;
            int preparedFrame = -1, completedFrame = -1, phase, step = -1;
            bool mainRendered, trailRendered;

            public Observation(Scene scene, bool expectedRadial)
            {
                isTrail = scene.path.EndsWith(TrailEffect, StringComparison.Ordinal);
                var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
                var cameras = Components<Camera>(scene).Where(camera => camera.isActiveAndEnabled && camera.cameraType == CameraType.Game).ToArray();
                main = cameras.Single(camera => camera.name == "Main Camera");
                bool radial = main.GetComponents<Behaviour>().Any(component => component && component.isActiveAndEnabled &&
                    component.GetType().FullName == "Omni.RadialCamera");
                if (radial != expectedRadial)
                    throw new InvalidOperationException("The history Main Camera is in an unexpected rendering mode.");
                if (isTrail)
                {
                    trailCamera = cameras.Single(camera => camera.name == "TrailCam");
                    trailMap = trailCamera.targetTexture;
                    if (!trailMap) throw new InvalidOperationException("TrailCam has no authored target texture.");
                    animator = Components<Animator>(scene).Single(value => value.name == "Sphere");
                    clip = animator.runtimeAnimatorController.animationClips.Single();
                    writer = animator.GetComponent<Renderer>();
                }
                else
                {
                    particles = Components<ParticleSystem>(scene).Single();
                    writer = particles.GetComponent<ParticleSystemRenderer>();
                }
                if (!writer || !writer.enabled || writer.forceRenderingOff)
                    throw new InvalidOperationException("The authored history writer is inactive.");
                var cameraData = new SerializedObject((trailCamera ? trailCamera : main).GetUniversalAdditionalCameraData());
                int rendererIndex = cameraData.FindProperty("m_RendererIndex").intValue;
                var renderer = (UniversalRendererData)pipeline.rendererDataList[rendererIndex];
                feature = renderer.rendererFeatures.Single(value => value && value.isActive &&
                    value.GetType().Name == "KeepFrameFeature");
                historyHandle = feature.GetType().GetField("m_OldFrameHandle", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("The renderer exposes no history texture for the clear control.");
                file = AssetDatabase.AssetPathToGUID(scene.path) + "-0.png";
                clock = SampleCaptureClock.Begin(main, isTrail ? 1.7f : 2f, trailCamera);
                previousTarget = main.targetTexture;
                target = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGB32);
                target.Create();
                main.targetTexture = target;
                if (isTrail) animator.enabled = false;
                else
                {
                    particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                    particles.useAutoRandomSeed = false;
                    particles.randomSeed = 1829;
                    writer.forceRenderingOff = true;
                }
            }

            static IEnumerable<T> Components<T>(Scene scene) where T : Component =>
                scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>());

            public void Begin()
            {
                Application.logMessageReceived += ObserveError;
                if (isTrail) RenderPipelineManager.beginCameraRendering += PrepareTrailFrame;
                RenderPipelineManager.endCameraRendering += CompleteCamera;
            }

            void PrepareTrailFrame(ScriptableRenderContext _, Camera camera)
            {
                if ((camera != main && camera != trailCamera) || preparedFrame == Time.frameCount) return;
                preparedFrame = Time.frameCount;
                mainRendered = trailRendered = false;
                try
                {
                    writer.forceRenderingOff = step < 0 || (phase == 1 && step < 10);
                    if (step >= 0) clip.SampleAnimation(animator.gameObject, Mathf.Min(step, 10) * 0.17f);
                }
                catch (Exception error) { End(error); }
            }

            void CompleteCamera(ScriptableRenderContext _, Camera camera)
            {
                if ((camera != main && camera != trailCamera) || completedFrame == Time.frameCount) return;
                mainRendered |= camera == main;
                trailRendered |= camera == trailCamera;
                if (!mainRendered || (isTrail && !trailRendered)) return;
                completedFrame = Time.frameCount;
                try
                {
                    if (step < 0)
                    {
                        ClearHistory();
                        if (!isTrail)
                        {
                            writer.forceRenderingOff = false;
                            particles.Simulate(2f, false, true, true);
                            if (particles.particleCount == 0)
                                throw new InvalidOperationException("The KeepFrame seed produced no particles.");
                        }
                    }
                    else if (!isTrail && step == 0)
                    {
                        writer.forceRenderingOff = true;
                        if (phase == 1) ClearHistory();
                    }
                    if (step++ != (isTrail ? 11 : 1)) return;
                    string suffix = phase == 0 ? "" : phase == 1 ? "-off" : "-repeat";
                    string stage = phase == 0 ? Step : Step + "-history" + suffix;
                    captureTimings.Add(clock.Receipt(stage, file, 1));
                    WriteFrame(target, stage, file);
                    if (isTrail) WriteFrame(trailMap, Step + "-history-map" + suffix, file);
                    step = -1;
                    if (++phase == 3) End(null);
                }
                catch (Exception error) { End(error); }
            }

            void ObserveError(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Assert or LogType.Exception)
                    End(new InvalidOperationException(message + "\n" + stack));
            }

            void End(Exception error)
            {
                Application.logMessageReceived -= ObserveError;
                RenderPipelineManager.beginCameraRendering -= PrepareTrailFrame;
                RenderPipelineManager.endCameraRendering -= CompleteCamera;
                EditorApplication.delayCall += () =>
                {
                    try
                    {
                        ((IDisposable)clock).Dispose();
                        main.targetTexture = previousTarget;
                        target.Release();
                        UnityEngine.Object.DestroyImmediate(target);
                        writer.forceRenderingOff = false;
                        if (isTrail) animator.enabled = true;
                        if (error != null) { Finish(error); return; }
                        SaveCaptureTimings(main.gameObject.scene.path, captureTimings);
                        Advance();
                    }
                    catch (Exception cleanupError) { Finish(cleanupError); }
                };
            }

            void ClearHistory()
            {
                var history = (RTHandle)historyHandle.GetValue(feature);
                if (history?.rt == null) throw new InvalidOperationException("The frame history was not allocated.");
                Clear(history.rt);
                Clear(isTrail ? trailMap : target);
            }

            static void Clear(RenderTexture texture)
            {
                var active = RenderTexture.active;
                try { RenderTexture.active = texture; GL.Clear(true, true, Color.clear); }
                finally { RenderTexture.active = active; }
            }

        }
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

    const string WaterScene = SampleWaterCapture.ScenePath;
    const string WaterSession = "Omni.Acceptance.WaterFrames";
    const string ToonSceneRoot = "Assets/Samples/Unity Toon Shader/0.16.1-preview/URP/Scenes/";
    const string ToonMirrorScene = ToonSceneRoot + "Mirror/MirrorTest.unity";
    const string ToonFireflyScene = ToonSceneRoot + "UnityChan_Firefly/UnityChan_Firefly.unity";
    const string OasisScene = "Assets/Scenes/Oasis/OasisScene.unity";
    const string TerrainUrpScene = "Assets/Samples/Shader Graph/17.6.0/Terrain/Scenes/TerrainURP.unity";
    const string ProductionReadyScene = "Assets/Samples/Shader Graph/17.6.0/ProductionReady/Scenes/URPProductionReadyShaders.unity";
    const string RsuvScenes = "Assets/Samples/Universal Render Pipeline/17.6.0/Renderer Shader User Value Samples/Scenes/";
    const int RsuvSeed = SampleRsuvInput.Seed;
    const float RsuvTime = SampleRsuvInput.TimeSeconds;
    const string ShipSetupScene = "Assets/Scenes/Cockpit/Scenes/ShipSetup.unity";
    const string ShadingRateLodScene = "Assets/ThirdParty/ShadingRateDemo/Scenes/LOD.unity";
    const string ShadingRateMdiScene = "Assets/ThirdParty/ShadingRateDemo/Scenes/MDI-Demo.unity";
    const string OutlineScene = "Assets/ThirdParty/PerObjectOutlineRenderGraph/Scenes/SampleScene.unity";
    const string VfxLearningScene = SamplePlayerAcceptance.VfxLearningScene;
    const string VolumetricFogPerspectiveScene = "Assets/VolumetricTests/Scenes/VolumetricFog_Perspective.unity";
    const string VolumetricFogOrthographicScene = "Assets/VolumetricTests/Scenes/VolumetricFog_Orthographic.unity";
    const string UrpFogSampleScene = "Assets/URPFog/Scenes/SampleScene.unity";
    const string UrpFogTransparentScene = "Assets/URPFog/Scenes/TransparentScene.unity";
    const string GrassScene = "Assets/GrassInstancer/Scenes/SampleScene.unity";
    const string GrassSession = "Omni.SampleAcceptance.GrassLifecycle";
    const string GrassEditorSession = "Omni.SampleAcceptance.GrassEditorVerification";
    static readonly string[] GrassPhases = { "convert", "repeat", "restore", "reenter" };

    static bool IsRsuvScene(string path) => path == RsuvScenes + "Agora.unity" || path == RsuvScenes + "LookDev.unity";

    /// <summary>Grass の標準復元または対数再適用を保存したプロジェクトで実描画を確認する。</summary>
    public static void GrassEditorVerification()
    {
        AssertAcceptanceIsolation();
        EnsurePipeline();
        if (Step != "grass-editor-standard" && Step != "grass-editor-radial")
            throw new InvalidOperationException("Grass Editor verification requires an explicit capture mode.");
        EditorSceneManager.OpenScene(GrassScene, OpenSceneMode.Single);
        SessionState.SetBool(GrassEditorSession, true);
        EditorApplication.delayCall += () => EditorApplication.isPlaying = true;
    }

    [InitializeOnLoadMethod]
    static void ResumeGrassEditorVerification()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(GrassEditorSession, false)) return;
            SessionState.EraseBool(GrassEditorSession);
            try
            {
                AssertAcceptanceIsolation();
                var scene = SceneManager.GetActiveScene();
                if (scene.path != GrassScene) throw new InvalidOperationException("Grass Editor capture scene changed.");
                var camera = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>())
                    .Single(item => item.isActiveAndEnabled && item.cameraType == CameraType.Game);
                SamplePlayerAcceptance.CaptureGrassInEditor(camera, Path.Combine(Output, Step + "-captures"),
                    Step == "grass-editor-standard", failure =>
                    {
                        if (failure.Length != 0) Debug.LogError(failure);
                        EditorApplication.Exit(failure.Length == 0 ? 0 : 1);
                    });
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        };
    }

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

            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.alonecraft.omni/package.json");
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

    static void WriteCaptureFile(string path, byte[] png)
    {
        // The report keeps the original path. Use the extended path only for Windows file I/O.
        if (Path.DirectorySeparatorChar == '\\' && path.Length >= 248)
            path = WindowsExtendedPath(Path.GetFullPath(path));
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, png);
    }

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
            {
                int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (missing == 0) continue;
                record.missingScripts += missing;
                var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(t.gameObject);
                record.missingScriptReferences.Add(new MissingScriptReference
                {
                    hierarchyPath = AnimationUtility.CalculateTransformPath(t, null),
                    assetPath = source ? AssetDatabase.GetAssetPath(source) : scene.path,
                    objectFileId = GlobalObjectId.GetGlobalObjectIdSlow(source ? source : t.gameObject).targetObjectId.ToString(),
                    count = missing
                });
            }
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
        if (scene.path != WaterScene && !CaptureWithAuthoredOrigin(scene, record, phase))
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

    static Shader WaterOcclusionShader(bool radial)
    {
        const string source = "Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader";
        string path = radial ? (string)Find("Omni.Editor.Manager.OmniShaderGenerator").GetMethod("Generate",
            new[] { typeof(string) }).Invoke(null, new object[] { source }) : source;
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
        if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Water occlusion shader unavailable: " +
            path + (shader ? " " + string.Join("\n", ShaderUtil.GetShaderMessages(shader).Select(m => m.message)) : ""));
        return shader;
    }

    [InitializeOnLoadMethod]
    static void ResumeWaterFrameCapture()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(WaterSession, false)) return;
            SessionState.EraseBool(WaterSession);
            try
            {
                AssertAcceptanceIsolation();
                var report = JsonUtility.FromJson<Report>(File.ReadAllText(Path.Combine(Output, Step + ".json")));
                var record = report.scenes.Single(s => s.path == WaterScene);
                var scene = SceneManager.GetActiveScene();
                if (scene.path != WaterScene) throw new InvalidOperationException("Water capture scene changed.");
                var camera = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Camera>())
                    .Single(c => c.name == "Main Camera" && c.isActiveAndEnabled);
                bool radial = Step == "convert" || Step == "repeat" || Step == "reenter";
                record.enabledRadialCameras = camera.GetComponents<Behaviour>().Count(b =>
                    b && b.isActiveAndEnabled && b.GetType().FullName == "Omni.RadialCamera");
                string key = AssetDatabase.AssetPathToGUID(WaterScene) + "-0.png";
                string PathFor(string phase) => Path.Combine(Output, "captures",
                    phase == "shown" ? Step : Step + "-water-" + phase, key);
                var runner = camera.GetComponents<MonoBehaviour>().First(b => b && b.isActiveAndEnabled);
                runner.StartCoroutine(SampleWaterCapture.Run(camera, WaterOcclusionShader(radial), radial, PathFor, error =>
                {
                    if (error != null) record.exception = error.ToString();
                    else
                    {
                        record.captures.Add(PathFor("shown"));
                        record.captureNotes.Add("PlayMode; shaderTimeSeconds=1; camera=" + camera.name);
                    }
                    Save(report);
                    EditorApplication.Exit(error == null ? 0 : 1);
                }, (phase, timing) =>
                {
                    timing.stage = phase == "shown" ? Step : Step + "-water-" + phase;
                    record.fixedTimeCaptures.Add(timing);
                }));
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        };
    }

    static MeshRenderer FindLodMesh(Scene scene)
    {
        const string meshPath = "Assets/ThirdParty/ShadingRateDemo/Grassland/Mesh/GrassLOD1.obj";
        return scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MeshRenderer>())
            .SingleOrDefault(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy &&
                renderer.TryGetComponent<MeshFilter>(out var filter) &&
                AssetDatabase.GetAssetPath(filter.sharedMesh) == meshPath);
    }

    static void PrepareLodMeshMaterial(Scene scene, SceneRecord record)
    {
        const string indirectMaterialGuid = "37232c80c4211a34d8ec9a528f03bce2";
        const string impostorTextureGuid = "1d951b04c5faa4f3b802456ca3029612";
        const string materialPath = "Assets/ThirdParty/ShadingRateDemo/Grassland/Materials/GrassLOD1Mesh.mat";
        const float cutoff = 0.4f;
        var grass = FindLodMesh(scene);
        if (!grass || !grass.sharedMaterial) return;
        string previous = AssetDatabase.GetAssetPath(grass.sharedMaterial);
        if (AssetDatabase.AssetPathToGUID(previous) != indirectMaterialGuid) return;

        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(impostorTextureGuid));
        if (!shader || !texture)
            throw new InvalidOperationException("The LOD mesh material requires URP Unlit and the authored grass impostor texture.");
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material)
        {
            if (material.shader != shader || material.GetTexture("_BaseMap") != texture ||
                material.GetFloat("_Cull") != (float)CullMode.Off || material.GetFloat("_AlphaClip") != 1 ||
                material.GetFloat("_Cutoff") != cutoff || !material.IsKeywordEnabled("_ALPHATEST_ON") ||
                material.renderQueue != (int)RenderQueue.AlphaTest || material.GetTag("RenderType", false) != "TransparentCutout")
                throw new InvalidOperationException("An existing LOD mesh material differs from the verified fixture settings.");
        }
        else
        {
            material = new Material(shader) { renderQueue = (int)RenderQueue.AlphaTest };
            material.SetTexture("_BaseMap", texture);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.SetFloat("_AlphaClip", 1);
            material.SetFloat("_Cutoff", cutoff);
            material.SetOverrideTag("RenderType", "TransparentCutout");
            material.EnableKeyword("_ALPHATEST_ON");
            AssetDatabase.CreateAsset(material, materialPath);
        }
        // The static OBJ is drawn by MeshRenderer; the authored indirect material needs buffers from MDI-Demo.
        grass.sharedMaterial = material;
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("The owned LOD scene could not be saved.");
        record.sourceAdjustment = previous + " -> " + materialPath + " (authored grass impostor texture, alpha cutoff 0.4, double-sided mesh)";
    }

    static void CaptureLodControls(Scene scene)
    {
        var grass = FindLodMesh(scene);
        if (grass != null) CaptureSubjectControls(scene, "lod", visible => grass.enabled = visible);
    }

    static void CaptureMdiControls(Scene scene)
    {
        var roots = scene.GetRootGameObjects();
        var grass = roots.SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>())
            .Single(item => item != null && item.isActiveAndEnabled && item.GetType().FullName == "GrasslandVolume");
        var tractor = roots.SelectMany(root => root.GetComponentsInChildren<Transform>())
            .Single(item => item.name == "Tractor");
        var renderers = tractor.GetComponentsInChildren<Renderer>().Where(item => item.enabled).ToArray();
        if (renderers.Length == 0) throw new InvalidOperationException("The authored MDI tractor has no enabled renderer.");

        CaptureSubjectControls(scene, "mdi-grass", visible => grass.enabled = visible);
        CaptureSubjectControls(scene, "mdi-tractor", visible =>
        {
            foreach (var renderer in renderers) renderer.enabled = visible;
        });
        if (Environment.GetCommandLineArgs().Contains("-acceptanceMdiLodProbe"))
            CaptureMdiLodDistance(scene, grass);
    }

    [Serializable]
    sealed class MdiLodDistanceReceipt
    {
        public float horizontalDistance, lodDistance, blendWidth;
        public int patchInstances, lod0Instances, lod1Instances;
        public Vector3 cameraPosition;
        public Quaternion cameraRotation;
        public float cameraFieldOfView;
        public string capture, patchSha256;
    }

    static void CaptureMdiLodDistance(Scene scene, MonoBehaviour volume)
    {
        var camera = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>())
            .Single(item => item.isActiveAndEnabled && item.CompareTag("MainCamera"));
        var type = volume.GetType();
        var layer = type.GetField("grass").GetValue(volume);
        var layerType = layer.GetType();
        var positionField = layerType.GetField("positions");
        var points = (Vector4[])positionField.GetValue(layer);
        var visibleField = layerType.GetField("visible");
        var visibleDetails = ((Array)type.GetField("details").GetValue(volume)).Cast<object>()
            .Where(detail => detail != null && (bool)visibleField.GetValue(detail)).ToArray();
        var hud = type.GetField("debugHud");
        bool priorHud = (bool)hud.GetValue(volume);
        var instances = (int[])type.Assembly.GetType("GrasslandStats", true).GetField("Instances").GetValue(null);
        float lodDistance = (float)layerType.GetField("lodDistance").GetValue(layer);
        float blendWidth = (float)type.GetField("lodBlend").GetValue(volume);
        float cullRadius = (float)type.GetField("cullRadius").GetValue(volume);

        const float patchRadius = 1f;
        float near = lodDistance - blendWidth / 2f - patchRadius - 1f;
        float far = lodDistance + blendWidth / 2f + patchRadius + 1f;
        if (points == null || points.Length == 0 || near <= camera.nearClipPlane || far + patchRadius >= cullRadius)
            throw new InvalidOperationException("The authored MDI grass cannot be observed on both sides of its LOD band.");

        var forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
        var direction = forward + Vector3.down;
        var aim = camera.transform.position + camera.transform.forward * lodDistance;
        var center = (Vector3)points.OrderBy(point => ((Vector3)point - aim).sqrMagnitude).First();
        var patch = points.Where(point => ((Vector3)point - center).sqrMagnitude <= patchRadius * patchRadius).ToArray();
        string patchSha256;
        using (var bytes = new MemoryStream())
        using (var writer = new BinaryWriter(bytes))
        using (var hash = SHA256.Create())
        {
            foreach (var point in patch)
            {
                writer.Write(point.x);
                writer.Write(point.y);
                writer.Write(point.z);
                writer.Write(point.w);
            }
            writer.Flush();
            bytes.Position = 0;
            patchSha256 = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
        var position = camera.transform.position;
        var rotation = camera.transform.rotation;
        bool physicalCamera = camera.usePhysicalProperties;
        var fov = camera.fieldOfView;
        var focalLength = camera.focalLength;

        bool CaptureLod(string view, float distance, int expectedLod)
        {
            camera.transform.SetPositionAndRotation(center - direction * distance, Quaternion.LookRotation(direction));
            camera.fieldOfView = 2f * Mathf.Atan(1.5f / (distance * direction.magnitude)) * Mathf.Rad2Deg;
            Array.Clear(instances, 0, instances.Length);
            var record = new SceneRecord { path = scene.path };
            CaptureCamera(camera, record, Step + "-mdi-lod-" + view, 1f);
            File.WriteAllText(Path.Combine(Output, Step + "-mdi-lod-" + view + ".json"),
                JsonUtility.ToJson(new MdiLodDistanceReceipt
                {
                    horizontalDistance = distance, lodDistance = lodDistance, blendWidth = blendWidth, patchInstances = patch.Length,
                    lod0Instances = instances[0], lod1Instances = instances[1], capture = record.captures.Single(),
                    cameraPosition = camera.transform.position, cameraRotation = camera.transform.rotation,
                    cameraFieldOfView = camera.fieldOfView, patchSha256 = patchSha256
                }, true));
            return instances[expectedLod] > 0 && instances[1 - expectedLod] == 0;
        }

        try
        {
            volume.enabled = false;
            positionField.SetValue(layer, patch);
            foreach (var detail in visibleDetails) visibleField.SetValue(detail, false);
            hud.SetValue(volume, true);
            volume.enabled = true;
            camera.usePhysicalProperties = false;
            bool nearMatched = CaptureLod("near", near, 0);
            bool farMatched = CaptureLod("far", far, 1);
            if (!nearMatched || !farMatched)
                throw new InvalidOperationException($"MDI grass LOD selection did not match. Near: {nearMatched}, far: {farMatched}.");
        }
        finally
        {
            volume.enabled = false;
            positionField.SetValue(layer, points);
            foreach (var detail in visibleDetails) visibleField.SetValue(detail, true);
            hud.SetValue(volume, priorHud);
            volume.enabled = true;
            camera.transform.SetPositionAndRotation(position, rotation);
            camera.usePhysicalProperties = physicalCamera;
            if (physicalCamera) camera.focalLength = focalLength;
            else camera.fieldOfView = fov;
        }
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
        if (step == null && HistoryCapture.IsSampleStage && HistoryCapture.NeedsPlayMode(scene.path))
        {
            string file = AssetDatabase.AssetPathToGUID(scene.path) + "-0.png";
            record.captures.Add(Path.Combine(Output, "captures", Step, file));
            record.captureNotes.Add("Game Camera via Play Mode; the subject controls are captured separately");
            return;
        }
        var cameras = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Camera>(true))
            .Where(c => c.enabled && c.gameObject.activeInHierarchy && c.cameraType == CameraType.Game)
            .OrderBy(c => c.depth).ToArray();
        if (cameras.Length == 0 && scene.path == ShipSetupScene && step == null)
        {
            CaptureShipSetup(scene, record);
            return;
        }
        if (cameras.Length == 0) { record.captureNotes.Add("Unavailable: no active Game camera"); return; }
        if (step == null && Environment.GetCommandLineArgs().Contains("-acceptanceShowcaseViews") &&
            FindFocusShowcase(scene) is { } showcase && showcase)
        {
            var camera = (Camera)showcase.GetType().GetField("gameViewCamera").GetValue(showcase);
            if (!camera)
                camera = cameras.SingleOrDefault(candidate => candidate.CompareTag("MainCamera") &&
                    (!candidate.TryGetComponent<UniversalAdditionalCameraData>(out var cameraData) ||
                     cameraData.renderType == CameraRenderType.Base));
            if (!camera || !cameras.Contains(camera))
                throw new InvalidOperationException("The Focus showcase camera is not an active Game camera.");
            CaptureFocusShowcase(showcase, camera, record);
            return;
        }
        foreach (var camera in cameras)
        {
            if (camera.TryGetComponent<UniversalAdditionalCameraData>(out var data) && data.renderType == CameraRenderType.Overlay)
            { record.captureNotes.Add("Overlay camera is captured by its base: " + camera.name); continue; }
            if (scene.path == ToonMirrorScene)
            {
                CaptureMirrorReflection(scene, camera, record, step ?? Step);
                continue;
            }
            if (scene.path == VolumetricFogPerspectiveScene || scene.path == VolumetricFogOrthographicScene)
            {
                CaptureRendererFeature(scene, camera, record, step ?? Step, "volumetric-fog",
                    "Assets/VolumetricTests/Pipelines/VolumetricFog_Renderer.asset", "VolumetricFogRendererFeature");
                continue;
            }
            if (scene.path == OutlineScene)
            {
                CaptureRendererFeature(scene, camera, record, step ?? Step, "outline",
                    "Assets/ThirdParty/PerObjectOutlineRenderGraph/Settings/URP-HighFidelity-Renderer.asset",
                    "BlurredBufferMultiObjectOutlineRendererFeature");
                continue;
            }
            if (IsRsuvScene(scene.path))
            {
                CaptureRsuv(scene, camera, record, step);
                continue;
            }
            if (scene.path == SamplePlayerAcceptance.FantasyDemoScene
                || (scene.path == SamplePlayerAcceptance.FantasyOriginalDemoScene
                    && AssetDatabase.AssetPathToGUID(scene.path) == "23d8661265deed742959416ea58475f7"))
            {
                // The authored waterfall shader uses render time for animation.
                CaptureAtFixedTimes(camera, record, step, 1f, 2f);
                if (Environment.GetCommandLineArgs().Contains("-acceptanceFantasyFogControls"))
                    CaptureFantasyFogControls(camera, record, step ?? Step);
                continue;
            }
            if (scene.path == ProductionReadyScene)
            {
                CaptureAtFixedTimes(camera, record, step, 1f, 2f);
                if (Step is "installed" or "convert")
                    CaptureProductionFoliageControls(scene, camera, record, step ?? Step);
                continue;
            }
            if (scene.path == "Assets/Samples/Shader Graph/17.6.0/FeatureExamples/Scenes/URPFeatureExamplesScene.unity")
            {
                // Interpolation Savings animates its UVs with shader time.
                CaptureAtFixedTimes(camera, record, step, 1f, 2f);
                continue;
            }
            if (scene.path == "Assets/Scenes/Cockpit/CockpitScene.unity" || scene.path == OasisScene)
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
                    CaptureGlitchFeatureOff(scene, camera, record, step ?? Step);
                    continue;
                }
                if (scene.path.EndsWith("/RendererFeatures/DistortTunnel/DistortTunnel.unity", StringComparison.Ordinal))
                {
                    CaptureDistortTunnel(scene, camera, record, step);
                    continue;
                }
            }
            CaptureCamera(camera, record, step);
            if (Step == "convert" && step == null && camera.CompareTag("MainCamera") &&
                (scene.path == ToonSceneRoot + "PointLightTest/PointLightTest.unity" ||
                 scene.path == ToonSceneRoot + "SceneLights Hi-Cut_Filter Test/SceneLights Hi-Cut_Filter Test.unity"))
                CaptureToonAuthoredFarControl(scene, camera, record);
        }
    }

    static MonoBehaviour FindFocusShowcase(Scene scene, bool allowDisabled = false) =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>())
            .SingleOrDefault(value => value && (value.isActiveAndEnabled || allowDisabled) && value.GetType().Name == "SamplesShowcase" &&
                value.GetType().GetField("PresentationMode")?.GetValue(value)?.ToString() == "Focus");

    static GameObject[] FocusDisplays(MonoBehaviour showcase, Camera camera)
    {
        var type = showcase.GetType();
        var displays = type.GetField("samplesPrefabs").GetValue(showcase) as GameObject[];
        var authoredCamera = (Camera)type.GetField("gameViewCamera").GetValue(showcase);
        if ((authoredCamera && authoredCamera != camera) ||
            displays == null || displays.Length == 0 ||
            displays.Any(display => !display || display.scene != camera.gameObject.scene) ||
            displays.Distinct().Count() != displays.Length)
            throw new InvalidOperationException("The Focus showcase has invalid or duplicate scene displays.");
        return displays;
    }

    static Transform FocusViewPoint(GameObject display)
    {
        var viewpoint = display.transform.Find("ViewPoint");
        if (!viewpoint)
            throw new InvalidOperationException("Missing authored ViewPoint for " + display.name);
        return viewpoint;
    }

    static void CaptureFocusShowcase(MonoBehaviour showcase, Camera camera, SceneRecord record)
    {
        var displays = FocusDisplays(showcase, camera);
        var position = camera.transform.position;
        var rotation = camera.transform.rotation;
        bool terrainParallaxControl = record.path == TerrainUrpScene &&
            Environment.GetCommandLineArgs().Contains("-acceptanceTerrainParallaxControl");
        bool terrainProduct = terrainParallaxControl &&
            Environment.GetCommandLineArgs().Contains("-acceptanceTerrainParallaxProduct");
        string requestedDisplay = Arg("-acceptanceShowcaseDisplay");
        bool particleControls = record.path == ParticleShowcaseScene &&
            Environment.GetCommandLineArgs().Contains("-acceptanceParticleShowcaseControls");
        int firstShowcaseCapture = record.captures.Count;
        var hiddenParticles = new SceneRecord { path = record.path };
        var restoredParticles = new SceneRecord { path = record.path };
        try
        {
            for (int index = 0; index < displays.Length; index++)
            {
                var display = displays[index];
                if (!string.IsNullOrEmpty(requestedDisplay) && display.name != requestedDisplay) continue;
                if (terrainParallaxControl &&
                    display.name is not ("TerrainCSNOHParallaxHeight" or "TerrainCSNOHHexParallaxHeight"))
                    continue;
                var viewpoint = FocusViewPoint(display);
                camera.transform.SetPositionAndRotation(viewpoint.position, viewpoint.rotation);
                var particles = display.GetComponentsInChildren<ParticleSystem>();
                var seedStates = particles.Select(system => (system.randomSeed, system.useAutoRandomSeed)).ToArray();
                int firstCapture = record.captures.Count;
                try
                {
                    foreach (float seconds in new[] { 1f, 2f })
                    {
                        foreach (var system in particles)
                            system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                        for (int particleIndex = 0; particleIndex < particles.Length; particleIndex++)
                        {
                            var system = particles[particleIndex];
                            system.useAutoRandomSeed = false;
                            system.randomSeed = (uint)(172768 + particleIndex);
                        }
                        foreach (var system in particles)
                            system.Simulate(seconds, withChildren: false, restart: true, fixedTimeStep: true);
                        string preset = $"showcase-{index:D2}-{display.name}";
                        CaptureCamera(camera, record, null, seconds, preset);
                        if (particleControls)
                        {
                            var renderers = particles.Select(system => system.GetComponent<ParticleSystemRenderer>())
                                .Where(renderer => renderer && !renderer.forceRenderingOff).Distinct().ToArray();
                            try
                            {
                                foreach (var renderer in renderers) renderer.forceRenderingOff = true;
                                CaptureCamera(camera, hiddenParticles, Step + "-particles-hidden", seconds, preset);
                            }
                            finally
                            {
                                foreach (var renderer in renderers) renderer.forceRenderingOff = false;
                            }
                            CaptureCamera(camera, restoredParticles, Step + "-particles-restored", seconds, preset);
                            record.captureNotes.Add($"Particle showcase {preset}; particles={particles.Sum(system => system.particleCount)}; renderers={renderers.Length}");
                        }
                    }
                }
                finally
                {
                    for (int particleIndex = 0; particleIndex < particles.Length; particleIndex++)
                    {
                        var system = particles[particleIndex];
                        system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                        system.randomSeed = seedStates[particleIndex].randomSeed;
                        system.useAutoRandomSeed = seedStates[particleIndex].useAutoRandomSeed;
                    }
                }
                if (record.captures.Count != firstCapture + 2)
                    throw new InvalidOperationException("Two fixed-time captures are required for " + display.name);
                if (requestedDisplay == display.name && terrainProduct && Step is "installed" or "convert")
                    CaptureTerrainDrawEvents(camera, record, $"showcase-{index:D2}-{display.name}");
                if (terrainProduct && Step == "installed")
                {
                    string sourceShader = display.name == "TerrainCSNOHParallaxHeight"
                        ? "Terrain/CSNOH Parallax Height" : "Terrain/CSNOH Hex Parallax Height";
                    CaptureTerrainNativeLodControl(camera, record, sourceShader, $"showcase-{index:D2}-{display.name}");
                }
                if (terrainParallaxControl && !terrainProduct && Step == "convert")
                {
                    string sourceShader = display.name == "TerrainCSNOHParallaxHeight"
                        ? "Terrain/CSNOH Parallax Height" : "Terrain/CSNOH Hex Parallax Height";
                    bool neutralSurface = Environment.GetCommandLineArgs().Contains("-acceptanceTerrainParallaxSurface");
                    bool disableMeshInstancing = Environment.GetCommandLineArgs().Contains("-acceptanceTerrainParallaxMeshInstancing");
                    bool physicalView = Environment.GetCommandLineArgs().Contains("-acceptanceTerrainParallaxPhysicalView");
                    bool pixelNormals = Environment.GetCommandLineArgs().Contains("-acceptanceTerrainParallaxPixelNormals");
                    CaptureTerrainPatchMaterialControl(camera, record, sourceShader, $"showcase-{index:D2}-{display.name}",
                        disableMeshInstancing || physicalView || pixelNormals,
                        neutralSurface ? TerrainShaderControl.NeutralSurface : TerrainShaderControl.None);
                    if (physicalView || pixelNormals)
                    {
                        CaptureTerrainPatchMaterialControl(camera, record, sourceShader, $"showcase-{index:D2}-{display.name}",
                            true, physicalView ? TerrainShaderControl.PhysicalView : TerrainShaderControl.PixelNormals);
                    }
                }
            }
            if (particleControls)
            {
                int expected = record.captures.Count - firstShowcaseCapture;
                if (hiddenParticles.captures.Count != expected || restoredParticles.captures.Count != expected)
                    throw new InvalidOperationException("Particle showcase visibility controls are incomplete.");
                record.fixedTimeCaptures.AddRange(hiddenParticles.fixedTimeCaptures);
                record.fixedTimeCaptures.AddRange(restoredParticles.fixedTimeCaptures);
            }
            int expectedTerrainCaptures = string.IsNullOrEmpty(requestedDisplay) ? 4 : 2;
            if (terrainParallaxControl && record.captures.Count != firstShowcaseCapture + expectedTerrainCaptures)
                throw new InvalidOperationException($"The selected terrain exhibits require {expectedTerrainCaptures} captures at 1 and 2 seconds.");
        }
        finally { camera.transform.SetPositionAndRotation(position, rotation); }
    }

    enum TerrainShaderControl { None, NeutralSurface, PhysicalView, PixelNormals }

    const string TerrainNormalMap = "_TerrainNormalmapTexture";
    const string TerrainHeightmapRecipSize = "_TerrainHeightmapRecipSize";
    const string TerrainPixelNormalKeyword = "_TERRAIN_INSTANCED_PERPIXEL_NORMAL";

    [Serializable] sealed class TerrainDrawEvent
    {
        public int index, instances, indices, vertices, drawCalls;
        public string shader, pass, kind, label, mesh;
        public string[] keywords;
        public Vector4[] patchData;
    }

    [Serializable] sealed class TerrainViewEvents
    {
        public string view, stage, status, reason;
        public Vector3 position;
        public Quaternion rotation;
        public float near, far, fieldOfView, pixelError;
        public string logicalNear, logicalFar;
        public float afterCaptureNear, afterCaptureFar;
        public int holeTexels;
        public bool drawInstanced;
        public int eventsInFrame, eventsRead;
        public List<TerrainDrawEvent> terrainEvents = new();
    }

    static void CaptureTerrainDrawEvents(Camera camera, SceneRecord record, string preset)
    {
        var terrain = camera.gameObject.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Terrain>())
            .Single(t => t.materialTemplate && t.materialTemplate.shader.name == "Terrain/CSNOH Parallax Height");
        var original = camera.transform.position;
        var rotation = camera.transform.rotation;
        var control = new SceneRecord { path = record.path };
        var collider = terrain.GetComponent<TerrainCollider>();
        var ray = new Ray(original, camera.transform.forward);
        RaycastHit hit = default;
        bool hasAnchor = collider && collider.Raycast(ray, out hit, camera.farClipPlane);
        float distance = hasAnchor ? hit.distance : 0f;
        string output = Path.Combine(Output, "terrain-events", Step);
        Directory.CreateDirectory(output);
        string exported = ExportTerrainGraph(AssetDatabase.GetAssetPath(terrain.materialTemplate.shader));
        File.WriteAllText(Path.Combine(output, "terrain.shader.txt"), exported);
        Shader patchProbe = null;
        Shader inputProbe = null;
        try
        {
            try { patchProbe = CreateTerrainLodReadbackShader(terrain.materialTemplate.shader.name, exported); }
            catch (Exception error) { File.WriteAllText(Path.Combine(output, "lod-probe-error.txt"), error.ToString()); }
            string probePath = Arg("-acceptanceTerrainInputShader");
            if (!string.IsNullOrEmpty(probePath)) inputProbe = ShaderUtil.CreateShaderAsset(File.ReadAllText(probePath), true);
            if (Environment.GetCommandLineArgs().Contains("-acceptanceTerrainFarBounds"))
            {
                if (!hasAnchor || !patchProbe || !inputProbe) throw new InvalidOperationException("Far capture needs the authored terrain ray and both GPU probes.");
                bool visualReview = Environment.GetCommandLineArgs().Contains("-acceptanceTerrainVisualReview");
                bool panelControl = Environment.GetCommandLineArgs().Contains("-acceptanceTerrainFarPanelControl");
                bool fog = RenderSettings.fog;
                try
                {
                    if (visualReview || panelControl) RenderSettings.fog = false;
                    if (visualReview)
                    {
                        CaptureCamera(camera, control, Step + "-far-visual-authored", 1f, preset);
                        try
                        {
                            terrain.gameObject.SetActive(false);
                            CaptureCamera(camera, control, Step + "-far-visual-authored-hidden", 1f, preset);
                        }
                        finally { terrain.gameObject.SetActive(true); }
                        CaptureCamera(camera, control, Step + "-far-visual-authored-restored", 1f, preset);
                    }
                    CaptureTerrainFarBounds(camera, terrain, hit.point, distance, patchProbe, inputProbe, control, preset, output, panelControl);
                    if (visualReview && Step == "convert")
                        SaveTerrainFarReview(camera, terrain, output);
                }
                finally
                {
                    if (!visualReview || Step != "convert") RenderSettings.fog = fog;
                }
                return;
            }
            foreach (var (view, factor) in new[] { ("authored", 1f), ("near", 0.5f), ("far", 2f) })
            {
                var receipt = new TerrainViewEvents { view = view, stage = Step, status = "Unavailable" };
                try
                {
                    if (factor != 1f && !hasAnchor) throw new InvalidOperationException("The authored center ray missed this TerrainCollider.");
                    camera.transform.SetPositionAndRotation(ray.GetPoint(distance * (1f - factor)), rotation);
                    receipt.position = camera.transform.position;
                    receipt.rotation = rotation;
                    receipt.fieldOfView = camera.fieldOfView;
                    receipt.near = camera.nearClipPlane;
                    receipt.far = camera.farClipPlane;
                    var driver = camera.GetComponents<MonoBehaviour>().FirstOrDefault(b => b && b.GetType().Name == "RadialCamera");
                    receipt.logicalNear = driver ? driver.GetType().GetProperty("EffectiveNearClip")?.GetValue(driver)?.ToString() : null;
                    receipt.logicalFar = driver ? driver.GetType().GetProperty("EffectiveFarClip")?.GetValue(driver)?.ToString() : null;
                    receipt.pixelError = terrain.heightmapPixelError;
                    receipt.drawInstanced = terrain.drawInstanced;
                    var data = terrain.terrainData;
                    receipt.holeTexels = data.GetHoles(0, 0, data.holesResolution, data.holesResolution)
                        .Cast<bool>().Count(surface => !surface);
                    if (view == "authored" && !string.IsNullOrEmpty(probePath)) TerrainVariantRecorder("ClearCurrentShaderVariantCollection");
                    CaptureCamera(camera, control, Step + "-terrain-" + view, 1f, preset);
                    if (view == "authored" && !string.IsNullOrEmpty(probePath))
                    {
                        try { SaveTerrainVariants(Path.Combine(output, "authored-variants.json")); }
                        catch (Exception error) { File.WriteAllText(Path.Combine(output, "variants-error.txt"), error.ToString()); }
                    }
                    if (inputProbe)
                    {
                        try { CaptureTerrainInputs(camera, inputProbe, output, view); }
                        catch (Exception error) { File.WriteAllText(Path.Combine(output, view + "-depth-error.txt"), error.ToString()); }
                    }
                    if (patchProbe)
                    {
                        var originalMaterial = terrain.materialTemplate;
                        var probeMaterial = new Material(originalMaterial) { shader = patchProbe, hideFlags = HideFlags.HideAndDontSave };
                        try
                        {
                            terrain.materialTemplate = probeMaterial;
                            CaptureCamera(camera, control, Step + "-terrain-lod-patches-" + view, 1f, preset);
                        }
                        finally
                        {
                            terrain.materialTemplate = originalMaterial;
                            UnityEngine.Object.DestroyImmediate(probeMaterial);
                        }
                    }
                    ReadTerrainDrawEvents(camera, terrain, receipt);
                }
                catch (Exception error) { receipt.reason = error.ToString(); }
                receipt.afterCaptureNear = camera.nearClipPlane;
                receipt.afterCaptureFar = camera.farClipPlane;
                File.WriteAllText(Path.Combine(output, view + ".json"), JsonUtility.ToJson(receipt, true));
            }
            camera.transform.SetPositionAndRotation(original, rotation);
            bool active = terrain.gameObject.activeSelf;
            try
            {
                terrain.gameObject.SetActive(false);
                CaptureCamera(camera, control, Step + "-terrain-hidden", 1f, preset);
            }
            finally { terrain.gameObject.SetActive(active); }
            CaptureCamera(camera, control, Step + "-terrain-restored", 1f, preset);
        }
        finally
        {
            camera.transform.SetPositionAndRotation(original, rotation);
            if (patchProbe) UnityEngine.Object.DestroyImmediate(patchProbe);
            if (inputProbe) UnityEngine.Object.DestroyImmediate(inputProbe);
            File.WriteAllText(Path.Combine(output, "view-captures.json"), JsonUtility.ToJson(control, true));
        }
    }

    [Serializable] sealed class TerrainFarObservation
    {
        public string condition, logicalNear, appliedLogicalFar;
        public float requestedBoundary, anchorDistance, fieldOfView, savedNear, savedFar, afterNear, afterFar;
        public Vector3 camera, anchor, worldBoundsCenter, worldBoundsExtents;
        public Quaternion rotation;
        public List<TerrainFarRay> physicalRays;
        public string panelVisibilityControl;
    }

    [Serializable] sealed class TerrainFarRay
    {
        public int x, y;
        public bool hit;
        public float eyeDepth;
    }

    const string TerrainFarReviewPresets = "Assets/OmniAcceptance/TerrainFarReviewPresets.json";

    [Serializable] sealed class TerrainFarReviewSettings
    {
        public TerrainFarObservation[] presets;
    }

    static void SaveTerrainFarReview(Camera camera, Terrain terrain, string output)
    {
        var presets = (from range in new[] { "physical", "extended" }
                       from position in new[] { "inside", "crossing", "outside" }
                       select JsonUtility.FromJson<TerrainFarObservation>(
                           File.ReadAllText(Path.Combine(output, range + "-" + position + ".json")))).ToArray();
        var showcase = FindFocusShowcase(camera.gameObject.scene, true);
        foreach (var display in FocusDisplays(showcase, camera))
        {
            if (!terrain.transform.IsChildOf(display.transform)) display.SetActive(false);
        }
        showcase.StopAllCoroutines();
        showcase.enabled = false;
        string data = JsonUtility.ToJson(new TerrainFarReviewSettings { presets = presets }, true);
        File.WriteAllText(TerrainFarReviewPresets, data);
        ApplyTerrainFarReviewPreset(camera, presets[1]);
        var scene = camera.gameObject.scene;
        bool drawHeightmap = terrain.drawHeightmap;
        try
        {
            // Omni can temporarily suppress the heightmap between renders. Persist the authored surface for reopening.
            terrain.drawHeightmap = true;
            PrefabUtility.RecordPrefabInstancePropertyModifications(terrain);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("Could not save the isolated Terrain review scene.");
        }
        finally { terrain.drawHeightmap = drawHeightmap; }
        File.WriteAllText(Path.Combine(output, "interactive-review-ready.json"), data);
    }

    static void ApplyTerrainFarReviewPreset(Camera camera, TerrainFarObservation preset)
    {
        var driver = camera.GetComponents<MonoBehaviour>().Single(
            item => item && item.isActiveAndEnabled && item.GetType().Name == "RadialCamera");
        camera.transform.SetPositionAndRotation(preset.camera, preset.rotation);
        camera.fieldOfView = preset.fieldOfView;
        camera.nearClipPlane = preset.savedNear;
        camera.farClipPlane = preset.savedFar;
        SamplePlayerAcceptance.SetTerrainLogicalFar(driver, preset.requestedBoundary);
        RenderSettings.fog = false;
        EditorApplication.QueuePlayerLoopUpdate();
    }

    public static void OpenTerrainFarReview()
    {
        if (!File.Exists(TerrainFarReviewPresets))
            throw new InvalidOperationException("This project does not contain the Terrain Far review presets.");
        EditorSceneManager.OpenScene(TerrainUrpScene, OpenSceneMode.Single);
        EditorApplication.ExecuteMenuItem("Window/General/Game");
        TerrainFarReviewWindow.ShowPanel();
    }

    public sealed class TerrainFarReviewWindow : EditorWindow
    {
        TerrainFarReviewSettings settings;
        int activePreset = 1;

        [MenuItem("Tools/Omni Verification/Terrain Far Review")]
        public static void ShowPanel() => GetWindow<TerrainFarReviewWindow>("Terrain Far").Show();

        void OnEnable()
        {
            if (File.Exists(TerrainFarReviewPresets))
                settings = JsonUtility.FromJson<TerrainFarReviewSettings>(File.ReadAllText(TerrainFarReviewPresets));
        }

        void OnGUI()
        {
            var scene = SceneManager.GetActiveScene();
            if (settings?.presets == null || scene.path != TerrainUrpScene)
            {
                EditorGUILayout.HelpBox("TerrainURP の確認用プロジェクトで使います。", MessageType.Info);
                return;
            }
            var camera = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>())
                .Single(item => item.name == "Main Camera");
            EditorGUILayout.LabelField("CSNOH Parallax Height", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("対数描画・霧オフ");
            for (int i = 0; i < settings.presets.Length; i++)
            {
                var preset = settings.presets[i];
                using (new EditorGUI.DisabledScope(i == activePreset))
                {
                    string position = preset.condition.Substring(preset.condition.IndexOf('-') + 1);
                    if (GUILayout.Button($"{preset.requestedBoundary:N0} m　{position}"))
                    {
                        ApplyTerrainFarReviewPreset(camera, preset);
                        activePreset = i;
                    }
                }
            }
            var selected = settings.presets[activePreset];
            EditorGUILayout.HelpBox($"地表中心への距離 {selected.anchorDistance:N0} m\ninside は全体、crossing は手前だけ、outside は地形が消える状態を確認します。", MessageType.Info);
        }
    }

    static void CaptureTerrainFarBounds(Camera camera, Terrain terrain, Vector3 anchor, float authoredDistance,
        Shader patchProbe, Shader inputProbe, SceneRecord control, string preset, string output, bool panelControl)
    {
        var position = camera.transform.position;
        var rotation = camera.transform.rotation;
        var forward = camera.transform.forward;
        float fov = camera.fieldOfView, far = camera.farClipPlane, near = camera.nearClipPlane;
        var driver = camera.GetComponents<MonoBehaviour>().SingleOrDefault(b => b && b.GetType().Name == "RadialCamera" && b.isActiveAndEnabled);
        if ((Step == "convert") != (driver != null)) throw new InvalidOperationException("Unexpected far capture camera mode.");
        var farField = driver ? driver.GetType().GetField("farClip") : null;
        var originalLogical = farField?.GetValue(driver);
        var originalMaterial = terrain.materialTemplate;
        var displays = FocusDisplays(FindFocusShowcase(camera.gameObject.scene, true), camera);
        var terrainDisplay = displays.Single(d => terrain.transform.IsChildOf(d.transform));
        var otherDisplays = displays.Where(d => d.activeSelf && !terrain.transform.IsChildOf(d.transform)).ToArray();
        var infoPanel = panelControl ? terrainDisplay.transform.Find("InfoPanel") : null;
        if (panelControl && (!infoPanel || !infoPanel.gameObject.activeInHierarchy))
            throw new InvalidOperationException("The Terrain Far panel control needs the visible authored InfoPanel.");
        var marker = new Material(originalMaterial) { shader = patchProbe, hideFlags = HideFlags.HideAndDontSave };
        var bounds = terrain.terrainData.bounds;
        string[] positions = { "inside", "crossing", "outside" };
        try
        {
            foreach (var d in otherDisplays) d.SetActive(false);
            foreach (var (range, boundary, margin) in new[] { ("physical", 80f, 24f), ("extended", far * 1.1f, far * .05f) })
            {
                if (driver) SamplePlayerAcceptance.SetTerrainLogicalFar(driver, boundary);
                for (int i = 0; i < positions.Length; i++)
                {
                    float distance = boundary + (i - 1) * margin;
                    string condition = range + "-" + positions[i];
                    string label = Step + "-far-" + condition;
                    camera.transform.SetPositionAndRotation(anchor - forward * distance, rotation);
                    camera.fieldOfView = 2f * Mathf.Atan(authoredDistance / distance * Mathf.Tan(fov * Mathf.Deg2Rad * .5f)) * Mathf.Rad2Deg;
                    if (infoPanel)
                    {
                        infoPanel.gameObject.SetActive(true);
                        CaptureCamera(camera, control, label + "-panel-shown", 1f, preset);
                        infoPanel.gameObject.SetActive(false);
                    }
                    void CaptureVisibility(string prefix)
                    {
                        CaptureCamera(camera, control, prefix + "-shown", 1f, preset);
                        try
                        {
                            terrain.gameObject.SetActive(false);
                            CaptureCamera(camera, control, prefix + "-hidden", 1f, preset);
                        }
                        finally { terrain.gameObject.SetActive(true); }
                        CaptureCamera(camera, control, prefix + "-restored", 1f, preset);
                    }
                    CaptureVisibility(label);
                    try
                    {
                        terrain.materialTemplate = marker;
                        CaptureCamera(camera, control, label + "-patches", 1f, preset);
                    }
                    finally { terrain.materialTemplate = originalMaterial; }
                    if (!driver)
                    {
                        // Extended stock reference supplies the depth of the actual visible surface past the saved Far.
                        try
                        {
                            camera.farClipPlane = boundary;
                            CaptureVisibility(label + "-reference-at-boundary");
                            camera.farClipPlane = Mathf.Max(far, distance + terrain.terrainData.size.magnitude);
                            CaptureVisibility(label + "-reference");
                            try { CaptureTerrainInputs(camera, inputProbe, output, condition + "-reference"); }
                            catch (Exception error) { File.WriteAllText(Path.Combine(output, condition + "-reference-depth-error.txt"), error.ToString()); }
                        }
                        finally { camera.farClipPlane = far; }
                    }
                    var receipt = new TerrainFarObservation {
                        condition = condition, requestedBoundary = boundary, anchorDistance = distance, anchor = anchor,
                        camera = camera.transform.position, rotation = rotation, fieldOfView = camera.fieldOfView,
                        savedNear = near, savedFar = far, afterNear = camera.nearClipPlane, afterFar = camera.farClipPlane,
                        logicalNear = driver?.GetType().GetProperty("EffectiveNearClip")?.GetValue(driver)?.ToString(),
                        appliedLogicalFar = driver?.GetType().GetProperty("EffectiveFarClip")?.GetValue(driver)?.ToString(),
                        worldBoundsCenter = terrain.GetPosition() + bounds.center, worldBoundsExtents = bounds.extents,
                        panelVisibilityControl = infoPanel ? infoPanel.name : null };
                    if (!driver && terrain.TryGetComponent<TerrainCollider>(out var collider))
                    {
                        receipt.physicalRays = new List<TerrainFarRay>();
                        float tanHalfFov = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
                        foreach (int x in new[] { 10, 100, 320, 420, 600 })
                        foreach (int y in new[] { 120, 180, 210, 240, 293, 318 })
                        {
                            Vector3 direction = rotation * new Vector3(
                                (2f * (x + 0.5f) / 640f - 1f) * tanHalfFov * (640f / 360f),
                                (1f - 2f * (y + 0.5f) / 360f) * tanHalfFov, 1f);
                            var sample = new TerrainFarRay { x = x, y = y };
                            sample.hit = collider.Raycast(new Ray(camera.transform.position, direction.normalized),
                                out RaycastHit surface, distance + terrain.terrainData.size.magnitude);
                            if (sample.hit)
                                sample.eyeDepth = Vector3.Dot(surface.point - camera.transform.position, forward);
                            receipt.physicalRays.Add(sample);
                        }
                    }
                    File.WriteAllText(Path.Combine(output, condition + ".json"), JsonUtility.ToJson(receipt, true));
                    if (camera.nearClipPlane != near || camera.farClipPlane != far) throw new InvalidOperationException("Camera clip settings were not restored.");
                }
            }
        }
        finally
        {
            if (driver) farField.SetValue(driver, originalLogical);
            camera.farClipPlane = far;
            camera.fieldOfView = fov;
            camera.transform.SetPositionAndRotation(position, rotation);
            terrain.materialTemplate = originalMaterial;
            if (infoPanel) infoPanel.gameObject.SetActive(true);
            foreach (var d in otherDisplays) d.SetActive(true);
            UnityEngine.Object.DestroyImmediate(marker);
        }
    }

    [Serializable] sealed class TerrainShaderVariant
    {
        public string shader, assetPath, keywords;
        public int passType;
    }

    [Serializable] sealed class TerrainShaderVariants
    {
        public List<TerrainShaderVariant> variants = new();
    }

    static void TerrainVariantRecorder(string method, params object[] arguments)
    {
        typeof(ShaderUtil).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, arguments);
    }

    static TerrainShaderVariants SaveTerrainVariants(string output)
    {
        string assetPath = AssetDatabase.GenerateUniqueAssetPath("Assets/OmniAcceptance/Editor/TerrainObserved.shadervariants");
        try
        {
            TerrainVariantRecorder("SaveCurrentShaderVariantCollection", assetPath);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var asset = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(assetPath);
            if (!asset || asset.variantCount == 0) throw new InvalidDataException("No GPU shader variants were recorded.");
            using var serialized = new SerializedObject(asset);
            var pairs = serialized.FindProperty("m_Shaders");
            var result = new TerrainShaderVariants();
            for (int i = 0; i < pairs.arraySize; ++i)
            {
                var pair = pairs.GetArrayElementAtIndex(i);
                var shader = (Shader)pair.FindPropertyRelative("first").objectReferenceValue;
                var variants = pair.FindPropertyRelative("second").FindPropertyRelative("variants");
                for (int j = 0; shader && j < variants.arraySize; ++j)
                {
                    var v = variants.GetArrayElementAtIndex(j);
                    result.variants.Add(new TerrainShaderVariant { shader = shader.name, assetPath = AssetDatabase.GetAssetPath(shader),
                        keywords = v.FindPropertyRelative("keywords").stringValue, passType = v.FindPropertyRelative("passType").intValue });
                }
            }
            File.WriteAllText(output, JsonUtility.ToJson(result, true));
            return result;
        }
        finally { if (File.Exists(assetPath)) AssetDatabase.DeleteAsset(assetPath); }
    }

    // This scope is only used for the measured fixed-view comparison Player.
    // INSTANCING_ON, DOTS_INSTANCING_ON and material keywords remain available for both terrain paths.
    static IDisposable BeginFixedTerrainBuild(string scenePath)
    {
        var scene = EditorSceneManager.OpenScene(scenePath);
        var showcase = FindFocusShowcase(scene, true);
        var camera = (Camera)showcase.GetType().GetField("gameViewCamera").GetValue(showcase);
        if (!camera) camera = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>()).Single(c => c.CompareTag("MainCamera"));
        var exhibit = FocusDisplays(showcase, camera).Single(display => display.name == Arg("-acceptanceShowcaseDisplay"));
        var view = FocusViewPoint(exhibit);
        var oldPosition = camera.transform.position;
        var oldRotation = camera.transform.rotation;
        var oldAsync = ShaderUtil.allowAsyncCompilation;
        TerrainShaderVariants observed;
        try
        {
            ShaderUtil.allowAsyncCompilation = false;
            camera.transform.SetPositionAndRotation(view.position, view.rotation);
            TerrainVariantRecorder("ClearCurrentShaderVariantCollection");
            using var clock = SampleCaptureClock.Begin(camera, 1f);
            foreach (var size in new[] { new Vector2Int(640, 360), new Vector2Int(1920, 1080) })
            {
                var target = RenderTexture.GetTemporary(size.x, size.y, 24, RenderTextureFormat.ARGB32);
                try
                {
                    var request = new RenderPipeline.StandardRequest { destination = target };
                    clock.Submit(camera, request);
                    clock.Submit(camera, request);
                }
                finally { RenderTexture.ReleaseTemporary(target); }
            }
            try { observed = SaveTerrainVariants(Path.Combine(Output, Step + "-observed-variants.json")); }
            catch (InvalidDataException error)
            {
                File.WriteAllText(Path.Combine(Output, Step + "-variant-recorder.txt"), error.Message);
                observed = new TerrainShaderVariants();
            }
        }
        finally
        {
            camera.transform.SetPositionAndRotation(oldPosition, oldRotation);
            ShaderUtil.allowAsyncCompilation = oldAsync;
        }
        var ray = new Ray(view.position, view.forward);
        var selected = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<TerrainCollider>())
            .Select(collider => (terrain: collider.GetComponent<Terrain>(), hit: collider.Raycast(ray, out var hit, camera.farClipPlane)
                ? hit.distance : float.PositiveInfinity)).Where(candidate => float.IsFinite(candidate.hit))
            .OrderBy(candidate => candidate.hit).Select(candidate => candidate.terrain).FirstOrDefault();
        if (!selected || !selected.materialTemplate)
            throw new InvalidOperationException("The fixed view did not hit the measured Terrain.");
        bool measuredBuild = Environment.GetCommandLineArgs().Contains("-acceptanceTerrainMeasuredBuild");
        if (measuredBuild)
        {
            FixedTerrainShaderPasses.MeasuredShaderPath = AssetDatabase.GetAssetPath(selected.materialTemplate.shader);
            File.WriteAllText(Path.Combine(Output, Step + "-compiled-forward-keywords.txt"),
                FixedTerrainShaderPasses.MeasuredShaderPath + Environment.NewLine);
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset").Single());
            string fogProperty = RenderSettings.fogMode switch {
                FogMode.Linear => "m_FogKeepLinear", FogMode.Exponential => "m_FogKeepExp", _ => "m_FogKeepExp2" };
            if (RenderSettings.fog) settings.FindProperty(fogProperty).boolValue = true;
            settings.ApplyModifiedPropertiesWithoutUndo();
            File.WriteAllText(Path.Combine(Output, Step + "-player-variant-settings.txt"),
                $"fog={RenderSettings.fogMode}; {fogProperty}={settings.FindProperty(fogProperty).boolValue}; strictShaderVariantMatching={PlayerSettings.strictShaderVariantMatching}");
            FindUnusedTerrainDisplays(scene, camera, view, selected);
        }
        var used = new HashSet<string>(observed.variants.SelectMany(v => v.keywords.Split(' ')), StringComparer.Ordinal);
        var terrains = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Terrain>(true))
            .Where(t => t.terrainData && t.materialTemplate && t.materialTemplate.shader).ToArray();
        var additional = terrains.Select(t => (shader: t.materialTemplate.shader.GetDependency("AddPassShader"),
            layers: t.terrainData.terrainLayers.Length)).Where(t => t.shader).GroupBy(t => t.shader.name);
        FixedTerrainShaderPasses.UnusedAddPasses = new HashSet<string>(additional.Where(group => group.All(t => t.layers <= 4))
            .Select(group => group.Key), StringComparer.Ordinal);
        var activePipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
        FixedTerrainShaderPasses.ForwardOnly = activePipeline.rendererDataList.Length > 0;
        foreach (var data in activePipeline.rendererDataList)
            FixedTerrainShaderPasses.ForwardOnly &= data is UniversalRendererData rd &&
                (rd.renderingMode == RenderingMode.Forward || rd.renderingMode == RenderingMode.ForwardPlus);
        File.WriteAllLines(Path.Combine(Output, Step + "-terrain-passes.txt"),
            new[] { "forwardOnly=" + FixedTerrainShaderPasses.ForwardOnly }.Concat(additional.Select(group =>
                group.Key + " maxLayers=" + group.Max(t => t.layers) + " omitted=" + FixedTerrainShaderPasses.UnusedAddPasses.Contains(group.Key))));
        var requestType = Find("Omni.Editor.Build.OmniBuildShaderRequest");
        object scopeRequest = Activator.CreateInstance(requestType);
        requestType.GetField("Label").SetValue(scopeRequest, "Fixed Terrain benchmark");
        requestType.GetField("Target").SetValue(scopeRequest, BuildTarget.StandaloneWindows64);
        ((List<string>)requestType.GetField("ScenePaths").GetValue(scopeRequest)).Add(scenePath);
        var omit = (HashSet<string>)requestType.GetField("StripKeywords").GetValue(scopeRequest);
        if (measuredBuild)
            foreach (var t in terrains)
                foreach (var dependency in new[] { "BaseMapGenShader", "BaseMapShader", "AddPassShader" })
                {
                    var shader = t.materialTemplate.shader.GetDependency(dependency);
                    if (shader) requestType.GetMethod("KeepShader").Invoke(scopeRequest, new object[] { shader, dependency });
                }
        string[] candidates = { "LIGHTMAP_ON", "DYNAMICLIGHTMAP_ON", "DIRLIGHTMAP_COMBINED", "LIGHTMAP_SHADOW_MIXING",
            "SHADOWS_SHADOWMASK", "_MAIN_LIGHT_SHADOWS", "_MAIN_LIGHT_SHADOWS_SCREEN", "_MAIN_LIGHT_SHADOWS_CASCADE",
            "_SHADOWS_SOFT", "_SHADOWS_SOFT_LOW", "_SHADOWS_SOFT_MEDIUM", "_SHADOWS_SOFT_HIGH",
            "_ADDITIONAL_LIGHTS_VERTEX", "_ADDITIONAL_LIGHTS", "_ADDITIONAL_LIGHT_SHADOWS", "_SCREEN_SPACE_OCCLUSION",
            "_SCREEN_SPACE_REFLECTION", "_LIGHT_COOKIES", "_LIGHT_LAYERS", "_DBUFFER_MRT1", "_DBUFFER_MRT2", "_DBUFFER_MRT3",
            "FOG_LINEAR", "FOG_EXP", "FOG_EXP2", "DEBUG_DISPLAY", "MATERIAL_QUALITY_HIGH", "MATERIAL_QUALITY_MEDIUM", "MATERIAL_QUALITY_LOW" };
        if (observed.variants.Any(v => v.shader == selected.materialTemplate.shader.name))
        {
            foreach (string keyword in candidates) if (!used.Contains(keyword)) omit.Add(keyword);
        }
        else
        {
            // Some Editor backends do not publish a tracked collection after an explicit camera submission.
            // Retain possibilities implied by the fixed scene's actual lights, lightmaps and pipeline.
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            omit.UnionWith(new[] { "DEBUG_DISPLAY", "_SCREEN_SPACE_REFLECTION" }.Where(k => !Shader.IsKeywordEnabled(k)));
            if (LightmapSettings.lightmaps.Length == 0) omit.UnionWith(new[] { "LIGHTMAP_ON", "DIRLIGHTMAP_COMBINED", "SHADOWS_SHADOWMASK", "LIGHTMAP_SHADOW_MIXING" });
            if (!Lightmapping.realtimeGI) omit.Add("DYNAMICLIGHTMAP_ON");
            if (!RenderSettings.fog || RenderSettings.fogMode != FogMode.Linear) omit.Add("FOG_LINEAR");
            if (!RenderSettings.fog || RenderSettings.fogMode != FogMode.Exponential) omit.Add("FOG_EXP");
            if (!RenderSettings.fog || RenderSettings.fogMode != FogMode.ExponentialSquared) omit.Add("FOG_EXP2");
            if (!pipeline.supportsAdditionalLightShadows) omit.Add("_ADDITIONAL_LIGHT_SHADOWS");
            if (!pipeline.supportsSoftShadows) omit.UnionWith(new[] { "_SHADOWS_SOFT", "_SHADOWS_SOFT_LOW", "_SHADOWS_SOFT_MEDIUM", "_SHADOWS_SOFT_HIGH" });
            if (pipeline.additionalLightsRenderingMode != LightRenderingMode.PerVertex) omit.Add("_ADDITIONAL_LIGHTS_VERTEX");
            if (!pipeline.supportsLightCookies) omit.Add("_LIGHT_COOKIES");
            if (!pipeline.useRenderingLayers) omit.Add("_LIGHT_LAYERS");
        }
        foreach (var path in observed.variants.Select(v => v.assetPath).Distinct())
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader) requestType.GetMethod("KeepShader").Invoke(scopeRequest, new object[] { shader, "captured fixed view" });
        }
        File.WriteAllLines(Path.Combine(Output, Step + "-unused-keywords.txt"), omit.OrderBy(k => k));
        if (!measuredBuild) PlayerSettings.strictShaderVariantMatching = true;
        return (IDisposable)Find("Omni.Editor.Build.OmniBuildShaderScope").GetMethod("Begin").Invoke(null, new[] { scopeRequest });
    }

    static string TerrainHierarchyKey(Transform t)
    {
        var indexes = new Stack<int>();
        for (; t; t = t.parent) indexes.Push(t.GetSiblingIndex());
        return string.Join("/", indexes);
    }

    static void FindUnusedTerrainDisplays(Scene scene, Camera camera, Transform view, Terrain selected)
    {
        var original = camera.transform.position;
        var rotation = camera.transform.rotation;
        var candidates = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Terrain>())
            .Where(t => t != selected && t.transform.childCount == 0).ToArray();
        var excluded = new List<Terrain>();
        var audit = new List<string>();
        try
        {
            camera.transform.SetPositionAndRotation(view.position, view.rotation);
            using var clock = SampleCaptureClock.Begin(camera, 1f);
            string[] Fingerprint()
            {
                var marks = new List<string>();
                using var hash = SHA256.Create();
                foreach (var size in new[] { new Vector2Int(640, 360), new Vector2Int(1920, 1080) })
                {
                    var target = RenderTexture.GetTemporary(size.x, size.y, 24, RenderTextureFormat.ARGB32);
                    var previous = RenderTexture.active;
                    var readback = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
                    try
                    {
                        var request = new RenderPipeline.StandardRequest { destination = target };
                        foreach (bool shown in new[] { true, false })
                        {
                            selected.gameObject.SetActive(shown);
                            clock.Submit(camera, request);
                            clock.Submit(camera, request);
                            RenderTexture.active = target;
                            readback.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                            marks.Add(BitConverter.ToString(hash.ComputeHash(readback.GetRawTextureData())));
                        }
                    }
                    finally
                    {
                        selected.gameObject.SetActive(true);
                        RenderTexture.active = previous;
                        RenderTexture.ReleaseTemporary(target);
                        UnityEngine.Object.DestroyImmediate(readback);
                    }
                }
                return marks.ToArray();
            }
            var reference = Fingerprint();
            foreach (var t in candidates)
            {
                t.gameObject.SetActive(false);
                excluded.Add(t);
                if (!Fingerprint().SequenceEqual(reference))
                {
                    excluded.Remove(t);
                    t.gameObject.SetActive(true);
                }
            }
            if (!Fingerprint().SequenceEqual(reference)) throw new InvalidOperationException("Terrain view pruning did not reproduce the original frame.");
            FixedTerrainBuildScene.Unused = new HashSet<string>(excluded.Select(t => TerrainHierarchyKey(t.transform)));
            var retainedShaders = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Terrain>(true))
                .Where(t => !excluded.Contains(t) && t.materialTemplate).Select(t => t.materialTemplate.shader)
                .Concat(scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .SelectMany(r => r.sharedMaterials).Where(m => m).Select(m => m.shader)).ToHashSet();
            FixedTerrainShaderPasses.OmittedSurfacePaths = excluded.Where(t => t.materialTemplate)
                .Select(t => t.materialTemplate.shader).Where(shader => shader && !retainedShaders.Contains(shader))
                .Select(AssetDatabase.GetAssetPath).ToHashSet(StringComparer.Ordinal);
            audit.Add("shown and hidden RGB hashes at 640x360 and 1920x1080: " + string.Join(", ", reference));
            foreach (var t in candidates.Append(selected))
                audit.Add($"{TerrainHierarchyKey(t.transform)} {t.transform.parent.name} {t.materialTemplate?.shader.name} omitted={excluded.Contains(t)}");
            File.WriteAllLines(Path.Combine(Output, Step + "-fixed-view-scene.txt"), audit);
        }
        finally
        {
            foreach (var t in excluded) t.gameObject.SetActive(true);
            camera.transform.SetPositionAndRotation(original, rotation);
        }
    }

    public sealed class FixedTerrainBuildScene : IProcessSceneWithReport
    {
        internal static HashSet<string> Unused;
        public int callbackOrder => -10000;
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || Unused == null || scene.path != TerrainUrpScene ||
                !Environment.GetCommandLineArgs().Contains("-acceptanceTerrainMeasuredBuild")) return;
            var removed = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Terrain>(true))
                .Where(t => Unused.Contains(TerrainHierarchyKey(t.transform))).ToArray();
            if (removed.Length != Unused.Count) throw new InvalidOperationException("Terrain build scene hierarchy changed before pruning.");
            foreach (var t in removed) UnityEngine.Object.DestroyImmediate(t.gameObject);
        }
    }

    public sealed class FixedTerrainShaderPasses : IPreprocessShaders
    {
        internal static HashSet<string> UnusedAddPasses;
        internal static bool ForwardOnly;
        internal static string MeasuredShaderPath;
        internal static HashSet<string> OmittedSurfacePaths;
        public int callbackOrder => 10010;
        public void OnProcessShader(Shader shader, UnityEditor.Rendering.ShaderSnippetData snippet,
            IList<UnityEditor.Rendering.ShaderCompilerData> variants)
        {
            if (UnusedAddPasses == null || !Environment.GetCommandLineArgs().Contains("-acceptanceTerrainFixedBuild")) return;
            if (OmittedSurfacePaths?.Contains(AssetDatabase.GetAssetPath(shader)) == true || UnusedAddPasses.Contains(shader.name) ||
                (ForwardOnly && snippet.passName == "GBuffer" && (shader.name.StartsWith("Terrain/", StringComparison.Ordinal) ||
                    shader.name.StartsWith("Hidden/Terrain/", StringComparison.Ordinal)))) variants.Clear();
            if (snippet.passName == "ForwardLit" && !string.IsNullOrEmpty(MeasuredShaderPath) &&
                AssetDatabase.GetAssetPath(shader) == MeasuredShaderPath)
            {
                var keywords = variants.Select(v => string.Join(" ", v.shaderKeywordSet.GetShaderKeywords()
                    .Select(k => k.name).OrderBy(k => k, StringComparer.Ordinal))).Distinct();
                File.AppendAllLines(Path.Combine(Output, Step + "-compiled-forward-keywords.txt"),
                    keywords.Select(k => snippet.shaderType + " " + k));
            }
        }
    }

    sealed class TerrainDepthInputs : ScriptableRenderPass
    {
        public readonly RTHandle depth, normals;
        readonly Material material;
        public bool executed;

        public TerrainDepthInputs(Material material, RTHandle depth, RTHandle normals)
        {
            this.material = material;
            this.depth = depth;
            this.normals = normals;
            renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
            ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal);
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var resources = frame.Get<UniversalResourceData>();
            if (!resources.cameraDepthTexture.IsValid() || !resources.cameraNormalsTexture.IsValid()) return;
            void Copy(TextureHandle source, RTHandle target, string passName, string property)
            {
                var blit = new RenderGraphUtils.BlitMaterialParameters(source, graph.ImportTexture(target), material, material.FindPass(passName))
                    { sourceTexturePropertyID = Shader.PropertyToID(property) };
                graph.AddBlitPass(blit, "Terrain input " + passName);
            }
            Copy(resources.cameraDepthTexture, depth, "Depth", "_CameraDepthTexture");
            Copy(resources.cameraNormalsTexture, normals, "Normals", "_CameraNormalsTexture");
            executed = true;
        }
    }

    static void CaptureTerrainInputs(Camera camera, Shader shader, string output, string view)
    {
        if (ShaderUtil.ShaderHasError(shader)) throw new InvalidDataException("Terrain input diagnostic shader has compiler errors.");
        var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        RTHandle MakeTarget(string label) => RTHandles.Alloc(640, 360, UnityEngine.Experimental.Rendering.GraphicsFormat.R32G32B32A32_SFloat,
            filterMode: FilterMode.Point, name: "Terrain " + label);
        var depth = MakeTarget("scene depth");
        var normals = MakeTarget("scene normals");
        var image = RenderTexture.GetTemporary(640, 360, 24, RenderTextureFormat.ARGB32);
        var previous = RenderTexture.active;
        try
        {
            using var clock = SampleCaptureClock.Begin(camera, 1f);
            var pass = new TerrainDepthInputs(material, depth, normals);
            clock.ObservePrimaryCamera = (renderer, _) => renderer.EnqueuePass(pass);
            clock.Submit(camera, new RenderPipeline.StandardRequest { destination = image });
            if (!pass.executed) throw new InvalidOperationException("URP did not issue both depth and normals copies.");
            void Save(RTHandle target, string label)
            {
                var pixels = new Texture2D(640, 360, TextureFormat.RGBAFloat, false, true);
                try
                {
                    RenderTexture.active = target.rt;
                    pixels.ReadPixels(new Rect(0, 0, 640, 360), 0, 0);
                    File.WriteAllBytes(Path.Combine(output, view + "-" + label + ".rgba32f"), pixels.GetRawTextureData<byte>().ToArray());
                }
                finally { UnityEngine.Object.DestroyImmediate(pixels); }
            }
            Save(depth, "depth");
            Save(normals, "normals");
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(image);
            depth.Release();
            normals.Release();
            UnityEngine.Object.DestroyImmediate(material);
        }
    }

    static Shader CreateTerrainLodReadbackShader(string originalName, string source)
    {
        const string pass = "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Terrain/PBRForwardPass.hlsl";
        const string final = "color = half4(color.rgb, 1.0h);";
        string include = "#include \"" + pass + "\"";
        string packageRoot = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(pass).resolvedPath;
        string code = File.ReadAllText(Path.Combine(packageRoot, "Editor/ShaderGraph/Includes/Terrain/PBRForwardPass.hlsl"));
        int forwardPassCount = source.Split(new[] { "Name \"ForwardLit\"" }, StringSplitOptions.None).Length - 1;
        if (code.Split(new[] { final }, StringSplitOptions.None).Length != 2 || forwardPassCount == 0 ||
            source.Split(new[] { include }, StringSplitOptions.None).Length != forwardPassCount + 1)
            throw new InvalidDataException("The generated ForwardLit pass could not be instrumented.");
        // The RGB bits encode 1 + log2(skipScale). Two brightnesses distinguish even/odd GPU instance IDs.
        string result = @"#if defined(UNITY_INSTANCING_ENABLED)
float skipScale = UNITY_ACCESS_INSTANCED_PROP(Terrain, _TerrainPatchInstanceData).z;
uint code = (uint)round(log2(max(skipScale, 1.0))) + 1u;
half brightness = (unity_InstanceID & 1u) ? 1.0h : 0.4h;
color = half4(brightness * float3(code & 1u, (code >> 1u) & 1u, (code >> 2u) & 1u), 1);
#else
color = half4(0.25h, 0.25h, 0.25h, 1);
#endif";
        code = code.Replace("#include \"TerrainVert.hlsl\"", "#include \"" + pass.Replace("PBRForwardPass", "TerrainVert") + "\"")
            .Replace(final, result);
        string instrumented = source.Replace("Shader \"" + originalName + "\"", "Shader \"Hidden/OmniAcceptance/TerrainLodReadback\"")
            .Replace(include, code);
        var shader = ShaderUtil.CreateShaderAsset(instrumented, true);
        if (shader && !ShaderUtil.ShaderHasError(shader)) return shader;
        string errors = shader ? string.Join("\n", ShaderUtil.GetShaderMessages(shader).Select(m => m.message)) : "No shader";
        if (shader) UnityEngine.Object.DestroyImmediate(shader);
        throw new InvalidDataException(errors);
    }

    static void ReadTerrainDrawEvents(Camera camera, Terrain terrain, TerrainViewEvents receipt)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const string prefix = "UnityEditorInternal.FrameDebuggerInternal.";
        var editor = typeof(EditorWindow).Assembly;
        var utility = editor.GetType(prefix + "FrameDebuggerUtility", true);
        var dataType = editor.GetType(prefix + "FrameDebuggerEventData", true);
        object Call(string name, params object[] args) => utility.GetMethod(name, flags).Invoke(null, args);
        object Field(object obj, string name) => obj.GetType().GetField(name).GetValue(obj);
        object Prop(string name) => utility.GetProperty(name, flags).GetValue(null);
        if (UnityEngine.FrameDebugger.enabled || !(bool)Prop("locallySupported"))
            throw new InvalidOperationException("A local unowned Frame Debugger is unavailable.");
        int oldRemote = (int)Call("GetRemotePlayerGUID");
        var limit = utility.GetProperty("limit", flags);
        int oldLimit = (int)limit.GetValue(null);
        var rt = RenderTexture.GetTemporary(640, 360, 24, RenderTextureFormat.ARGB32);
        try
        {
            var request = new RenderPipeline.StandardRequest { destination = rt };
            using var clock = SampleCaptureClock.Begin(camera, 1f);
            clock.Submit(camera, request);
            Call("SetEnabled", true, UnityEditorInternal.ProfilerDriver.connectedProfiler);
            void CaptureEvents()
            {
                Call("EnterCapturingScope");
                try { clock.Submit(camera, request); }
                finally { Call("LeaveCapturingScope"); }
            }
            CaptureEvents();
            var events = (Array)Call("GetFrameEvents");
            receipt.eventsInFrame = events.Length;
            var labels = Enumerable.Range(0, events.Length).Select(i => (string)Call("GetFrameEventInfoName", i)).ToArray();
            string target = terrain.materialTemplate.shader.name;
            for (int index = 0; index < events.Length; index++)
            {
                var data = Activator.CreateInstance(dataType, true);
                dataType.GetField("m_FrameEventIndex").SetValue(data, -1);
                bool ReadSelected() => (bool)Call("GetFrameEventData", index, data) && (int)Field(data, "m_FrameEventIndex") == index;
                string kind = Field(events.GetValue(index), "m_Type").ToString();
                if (!ReadSelected())
                {
                    if (!kind.Contains("Batch") && !kind.Contains("Draw") && !kind.Contains("Mesh")) continue;
                    limit.SetValue(null, index + 1);
                    CaptureEvents();
                    var replay = (Array)Call("GetFrameEvents");
                    bool same = replay.Length > index && Field(replay.GetValue(index), "m_Type").ToString() == kind &&
                        (string)Call("GetFrameEventInfoName", index) == labels[index] && ReadSelected();
                    limit.SetValue(null, events.Length);
                    CaptureEvents();
                    if (!same) continue;
                }
                receipt.eventsRead++;
                string shader = (string)Field(data, "m_RealShaderName");
                if (shader != target || (int)Field(data, "m_IndexCount") == 0) continue;
                var shaderInfo = Field(data, "m_ShaderInfo");
                var vectors = ((Array)Field(shaderInfo, "m_Vectors")).Cast<object>().Concat(
                    ((Array)Field(shaderInfo, "m_CBuffers")).Cast<object>().SelectMany(buffer =>
                        ((Array)Field(buffer, "m_Vectors")).Cast<object>()));
                receipt.terrainEvents.Add(new TerrainDrawEvent {
                    index = index, shader = shader, pass = (string)Field(data, "m_PassName"),
                    kind = kind, label = labels[index], mesh = (Field(data, "m_Mesh") as Mesh)?.name,
                    instances = (int)Field(data, "m_InstanceCount"), indices = (int)Field(data, "m_IndexCount"),
                    vertices = (int)Field(data, "m_VertexCount"), drawCalls = (int)Field(data, "m_DrawCallCount"),
                    keywords = ((Array)Field(shaderInfo, "m_Keywords")).Cast<object>().Select(k => (string)Field(k, "m_Name")).ToArray(),
                    patchData = vectors.Where(v => (string)Field(v, "m_Name") == "_TerrainPatchInstanceData")
                        .Select(v => (Vector4)Field(v, "m_Value")).ToArray()
                });
            }
            receipt.status = receipt.terrainEvents.Count > 0 ? "Observed" : "Unavailable";
            if (receipt.terrainEvents.Count == 0) receipt.reason = "No indexed draw attributable to the selected shader.";
        }
        finally
        {
            try { Call("SetEnabled", false, oldRemote); }
            finally
            {
                if (oldLimit > 0) limit.SetValue(null, oldLimit);
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }

    static void CaptureTerrainNativeLodControl(Camera camera, SceneRecord record, string sourceShader, string preset)
    {
        var terrain = camera.gameObject.scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Terrain>())
            .Single(candidate => candidate.materialTemplate && candidate.materialTemplate.shader &&
                candidate.materialTemplate.shader.name == sourceShader);
        float original = terrain.heightmapPixelError;
        var control = new SceneRecord { path = record.path };
        try
        {
            terrain.heightmapPixelError = Mathf.Min(original, 1f);
            record.captureNotes.Add(
                FormattableString.Invariant($"Terrain native LOD {preset}: heightmapPixelError {original:R} -> {terrain.heightmapPixelError:R}"));
            if (terrain.heightmapPixelError >= original) return;
            CaptureCamera(camera, control, Step + "-terrain-native-lod", 1f, preset);
        }
        finally { terrain.heightmapPixelError = original; }
        CaptureCamera(camera, control, Step + "-terrain-native-lod-restored", 1f, preset);
        record.fixedTimeCaptures.AddRange(control.fixedTimeCaptures);
    }

    static void CaptureTerrainPatchMaterialControl(Camera camera, SceneRecord record, string sourceShader, string preset,
        bool disableMeshInstancing, TerrainShaderControl shaderControl)
    {
        const string controlShader = "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit";
        var terrain = camera.gameObject.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Terrain>())
            .Single(candidate => candidate.materialTemplate && candidate.materialTemplate.shader &&
                candidate.materialTemplate.shader.name == sourceShader);
        var original = terrain.materialTemplate;
        bool originallyInstanced = terrain.drawInstanced;
        bool usesTestShader = shaderControl != TerrainShaderControl.None;
        var shader = usesTestShader ? CreateTerrainShaderControl(original.shader, preset, shaderControl)
            : disableMeshInstancing ? original.shader : Shader.Find(controlShader);
        if (!shader || !shader.isSupported)
            throw new InvalidOperationException("The terrain control shader is unavailable.");

        string expectedShader = shader.name;
        var temporary = usesTestShader || disableMeshInstancing
            ? new Material(original) { shader = shader } : new Material(shader);
        temporary.hideFlags = HideFlags.HideAndDontSave;
        var control = new SceneRecord { path = record.path };
        var restored = new SceneRecord { path = record.path };
        string controlStage = Step + (shaderControl == TerrainShaderControl.PhysicalView ? "-terrain-physical-view" :
            shaderControl == TerrainShaderControl.PixelNormals ? "-terrain-pixel-normals" : "-terrain-patch-material");
        MaterialPropertyBlock originalSplat = null;
        try
        {
            if (usesTestShader)
            {
                var keywords = original.enabledKeywords.Select(keyword => shader.keywordSpace.FindKeyword(keyword.name)).ToArray();
                if (keywords.Any(keyword => !keyword.isValid))
                    throw new InvalidDataException("The isolated terrain shader lost an active material keyword: " + sourceShader);
                temporary.enabledKeywords = keywords;
            }
            // TerrainLit can otherwise select the native instanced surface for this camera.
            if (disableMeshInstancing) temporary.enableInstancing = false;
            else if (!usesTestShader) terrain.drawInstanced = false;
            if (shaderControl == TerrainShaderControl.PixelNormals)
            {
                var normalMap = terrain.normalmapTexture;
                int resolution = terrain.terrainData.heightmapResolution;
                if (!originallyInstanced || !original.IsKeywordEnabled(TerrainPixelNormalKeyword) ||
                    !normalMap || normalMap.width != resolution || normalMap.height != resolution)
                    throw new InvalidOperationException("The authored Terrain normal texture is unavailable: " + sourceShader);
                originalSplat = new MaterialPropertyBlock();
                terrain.GetSplatMaterialPropertyBlock(originalSplat);
                var controlSplat = new MaterialPropertyBlock();
                terrain.GetSplatMaterialPropertyBlock(controlSplat);
                controlSplat.SetTexture(TerrainNormalMap, normalMap);
                controlSplat.SetVector(TerrainHeightmapRecipSize, TerrainNormalTextureSize(resolution));
                terrain.SetSplatMaterialPropertyBlock(controlSplat);
            }
            terrain.materialTemplate = temporary;
            CaptureCamera(camera, control, controlStage, 1f, preset);
        }
        finally
        {
            terrain.materialTemplate = original;
            terrain.drawInstanced = originallyInstanced;
            if (originalSplat != null) terrain.SetSplatMaterialPropertyBlock(originalSplat);
            UnityEngine.Object.DestroyImmediate(temporary);
            if (usesTestShader) UnityEngine.Object.DestroyImmediate(shader);
        }
        CaptureCamera(camera, restored, controlStage + "-restored", 1f, preset);
        if (control.captures.Count != 1 || restored.captures.Count != 1)
            throw new InvalidOperationException("The terrain patch material control is incomplete: " + sourceShader);

        record.fixedTimeCaptures.AddRange(control.fixedTimeCaptures);
        record.fixedTimeCaptures.AddRange(restored.fixedTimeCaptures);
        record.terrainSurfaceObservations.AddRange(control.terrainSurfaceObservations);
        record.terrainSurfaceObservations.AddRange(restored.terrainSurfaceObservations);
        if (!control.terrainSurfaceObservations.Any(entry => entry.shader == expectedShader &&
                entry.patchShader == expectedShader && string.IsNullOrEmpty(entry.material) &&
                entry.backendSuppressesNative && entry.frustumCandidates > 0 &&
                (!disableMeshInstancing || !entry.patchMeshInstancing)))
        {
            record.captureNotes.Add("Terrain patch material control unavailable: the replacement did not draw with the patch backend.");
        }
    }

    static Vector4 TerrainNormalTextureSize(int resolution) =>
        new Vector4(1f / resolution, 1f / resolution, 1f / (resolution - 1), 1f / (resolution - 1));

    static Shader CreateTerrainShaderControl(Shader sourceShader, string preset, TerrainShaderControl control)
    {
        AssertAcceptanceIsolation();
        string graph = AssetDatabase.GetAssetPath(sourceShader);
        if (!graph.StartsWith("Assets/Radial/", StringComparison.Ordinal) || !graph.EndsWith(".shadergraph", StringComparison.Ordinal))
            throw new InvalidDataException("The patch material does not use the generated Shader Graph: " + graph);
        string source = ExportTerrainGraph(graph);
        return CreateTerrainShaderControlFromSource(sourceShader, preset, control, graph, source);
    }

    static string ExportTerrainGraph(string graph)
    {
        var importer = AssetImporter.GetAtPath(graph);
        var emit = importer?.GetType().GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .SingleOrDefault(method =>
            {
                var parameters = method.GetParameters();
                return method.Name == "GetShaderText" && method.ReturnType == typeof(string) &&
                    parameters.Length == 4 && parameters[0].ParameterType == typeof(string) && parameters[1].IsOut &&
                    parameters[2].ParameterType.Name == "AssetCollection" && parameters[3].IsOut;
            });
        if (emit == null) throw new InvalidOperationException("Shader Graph exporter is unavailable.");
        var collection = Activator.CreateInstance(emit.GetParameters()[2].ParameterType, nonPublic: true);
        string source = (string)emit.Invoke(null, new object[] { graph, null, collection, null });
        if (string.IsNullOrEmpty(source)) throw new InvalidDataException("The generated terrain shader is empty: " + graph);
        return source;
    }

    static Shader CreateTerrainShaderControlFromSource(Shader sourceShader, string preset, TerrainShaderControl control,
        string graph, string source)
    {
        string header = "Shader \"" + sourceShader.name + "\"";
        string name = "Hidden/OmniAcceptance/Terrain" + control + "/" + preset;
        if (!source.TrimStart().StartsWith(header, StringComparison.Ordinal))
            throw new InvalidDataException("The exported terrain shader name differs from the patch material: " + graph);
        int patchedPasses;
        string modified = control switch
        {
            TerrainShaderControl.PhysicalView => ReplaceTerrainViewDirection(source, out patchedPasses),
            TerrainShaderControl.PixelNormals => EnableTerrainPixelNormals(source, out patchedPasses),
            _ => NeutralizeTerrainSurface(source, out patchedPasses),
        };
        if (patchedPasses == 0) throw new InvalidDataException("No generated terrain shader inputs matched the control: " + graph);
        modified = modified.Replace(header, "Shader \"" + name + "\"");
        string folder = control == TerrainShaderControl.PhysicalView ? "terrain-view-source" :
            control == TerrainShaderControl.PixelNormals ? "terrain-pixel-normal-source" : "terrain-surface-source";
        string shaderFile = control == TerrainShaderControl.PhysicalView ? "physical-view.shader" :
            control == TerrainShaderControl.PixelNormals ? "pixel-normals.shader" : "neutral-surface.shader";
        string receipt = Path.Combine(Output, folder, preset);
        Directory.CreateDirectory(receipt);
        File.WriteAllText(Path.Combine(receipt, "generated.shader"), source);
        File.WriteAllText(Path.Combine(receipt, shaderFile), modified);
        File.WriteAllLines(Path.Combine(receipt, "source.txt"), new[] { graph, name, patchedPasses.ToString() });
        var result = ShaderUtil.CreateShaderAsset(modified, true);
        if (result && !ShaderUtil.ShaderHasError(result)) return result;
        if (result) UnityEngine.Object.DestroyImmediate(result);
        throw new InvalidDataException("The isolated terrain shader did not compile: " + graph);
    }

    static string EnableTerrainPixelNormals(string source, out int patchedPasses)
    {
        const string input = "#include \"Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl\"";
        const string patch = "\n#if !defined(UNITY_INSTANCING_ENABLED) && defined(_TERRAIN_INSTANCED_PERPIXEL_NORMAL)\n" +
            "#define ENABLE_TERRAIN_PERPIXEL_NORMAL\n" +
            "TEXTURE2D(_TerrainNormalmapTexture);\n" +
            "SAMPLER(sampler_TerrainNormalmapTexture);\n" +
            "float4 _TerrainHeightmapRecipSize;\n" +
            "#endif\n";
        patchedPasses = (source.Length - source.Replace(input, "").Length) / input.Length;
        return source.Replace(input, input + patch);
    }

    static string ReplaceTerrainViewDirection(string source, out int patchedPasses)
    {
        const string rasterView = "output.WorldSpaceViewDirection = GetWorldSpaceNormalizeViewDir(input.positionWS);";
        const string worldToTangent = "output.TangentSpaceViewDirection = mul(tangentSpaceTransform, output.WorldSpaceViewDirection);";
        const string logicalView = "output.OmniLogicalViewDirection = input.OmniLogicalViewDirection;";
        const string pattern = "SurfaceDescriptionInputs BuildSurfaceDescriptionInputs\\(Varyings input\\)\\s*\\{[^}]*\\}";
        int matched = 0;
        string modified = System.Text.RegularExpressions.Regex.Replace(source, pattern, match =>
        {
            string function = match.Value;
            if (!function.Contains(rasterView, StringComparison.Ordinal) ||
                !function.Contains(logicalView, StringComparison.Ordinal) ||
                !function.Contains(worldToTangent, StringComparison.Ordinal)) return function;
            matched++;
            return function.Replace(rasterView,
                "output.WorldSpaceViewDirection = SafeNormalize(input.OmniLogicalViewDirection);");
        });
        patchedPasses = matched;
        return modified;
    }

    static string NeutralizeTerrainSurface(string source, out int patchedPasses)
    {
        const string surfaceDeclaration = "SurfaceDescription surface = (SurfaceDescription)0;";
        const string endOfSurface = "return surface;";
        int position = 0;
        patchedPasses = 0;
        var modified = new StringBuilder(source.Length);
        while (true)
        {
            int from = source.IndexOf(surfaceDeclaration, position, StringComparison.Ordinal);
            if (from < 0) break;
            int end = source.IndexOf(endOfSurface, from, StringComparison.Ordinal);
            if (end < 0) throw new InvalidDataException("The generated terrain surface has no return.");
            string surface = source.Substring(from, end - from);
            modified.Append(source, position, end - position);
            if (surface.Contains("surface.BaseColor =", StringComparison.Ordinal))
            {
                // Change only surface values. Vertex, depth output, material properties and pass state stay authored.
                modified.AppendLine("surface.BaseColor = float3(0.82, 0.26, 0.08);");
                if (surface.Contains("surface.NormalTS =", StringComparison.Ordinal)) modified.AppendLine("surface.NormalTS = float3(0, 0, 1);");
                if (surface.Contains("surface.Smoothness =", StringComparison.Ordinal)) modified.AppendLine("surface.Smoothness = 0;");
                if (surface.Contains("surface.Occlusion =", StringComparison.Ordinal)) modified.AppendLine("surface.Occlusion = 1;");
                if (surface.Contains("surface.Metallic =", StringComparison.Ordinal)) modified.AppendLine("surface.Metallic = 0;");
                patchedPasses++;
            }
            position = end;
        }
        modified.Append(source, position, source.Length - position);
        return modified.ToString();
    }

    static void CaptureToonAuthoredFarControl(Scene scene, Camera camera, SceneRecord record)
    {
        var driver = camera.GetComponent(Find("Omni.RadialCamera")) as Behaviour;
        if (!driver || !driver.isActiveAndEnabled) return;
        var far = driver.GetType().GetField("farClip");
        var fromString = far.FieldType.GetMethod("FromString", new[] { typeof(string) });
        var markDirty = Find("Omni.RadialGlobalRenderSystem").GetMethod("MarkDirty");
        object authoredFar = fromString.Invoke(null, new object[]
        {
            camera.farClipPlane.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
        });
        object savedFar = far.GetValue(driver);
        var matched = new SceneRecord { path = scene.path };
        try
        {
            far.SetValue(driver, authoredFar);
            markDirty.Invoke(null, null);
            CaptureCamera(camera, matched, Step + "-toon-authored-far");
        }
        finally
        {
            far.SetValue(driver, savedFar);
            markDirty.Invoke(null, null);
        }
        var restored = new SceneRecord { path = scene.path };
        CaptureCamera(camera, restored, Step + "-toon-far-restored");
        record.fixedTimeCaptures.AddRange(matched.fixedTimeCaptures);
        record.fixedTimeCaptures.AddRange(restored.fixedTimeCaptures);
        record.toonCameraObservations.AddRange(matched.toonCameraObservations);
        record.toonCameraObservations.AddRange(restored.toonCameraObservations);
    }

    static MonoBehaviour[] GetRsuvBodies(Scene scene, Type type)
    {
        if (type == null)
            throw new InvalidOperationException("The RSUV sample's animation controller is missing.");
        var bodies = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren(type))
            .Cast<MonoBehaviour>().Where(body => body.isActiveAndEnabled).ToArray();
        if (bodies.Length == 0)
            throw new InvalidOperationException("RSUV capture requires active character animation controllers.");
        return bodies;
    }

    static void CaptureRsuv(Scene scene, Camera camera, SceneRecord record, string step)
    {
        Type type = Find("BodyRSUV");
        var bodies = GetRsuvBodies(scene, type);
        bool agora = scene.name == "Agora";
        var pose = new SampleRsuvInput.Pose(type);
        var observedBodies = new List<RsuvBodyCapture>(bodies.Length);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var body in bodies)
        {
            string objectId = GlobalObjectId.GetGlobalObjectIdSlow(body).ToString();
            if (!ids.Add(objectId))
                throw new InvalidOperationException("RSUV capture found duplicate character IDs: " + objectId);
            int seed = agora ? SampleRsuvInput.CharacterSeed(objectId) : RsuvSeed;
            var input = pose.Apply(body);
            // BodyRSUV packs the appearance and animation into the value sent to each renderer.
            uint packed = input.Packed;
            observedBodies.Add(new RsuvBodyCapture
            {
                objectId = objectId,
                name = body.name,
                seed = seed,
                appearanceBits = (int)(packed & 0xFFFFF),
                authoredFps = input.Fps,
                fpsOffset = input.FpsOffset,
                timeOffsetSeconds = input.TimeOffset,
                localScale = body.transform.localScale,
                requestedFrame = input.RequestedFrame,
                renderedFrame = (int)((packed >> 20) & 0x7F),
                transitionStep = (int)((packed >> 27) & 0x7),
                animationFrom = (int)((packed >> 30) & 1),
                animationTo = (int)(packed >> 31)
            });
        }
        int before = record.captures.Count;
        CaptureCamera(camera, record, step, RsuvTime);
        if (record.captures.Count != before + 1)
            throw new InvalidOperationException("RSUV fixed-time capture failed: " + string.Join("; ", record.captureNotes));
        record.rsuvBodies.AddRange(observedBodies.OrderBy(body => body.objectId, StringComparer.Ordinal));
        record.captureNotes.Add($"RSUV capture: seed={RsuvSeed}, perBodySeed={agora}, elapsed={RsuvTime}, bodies={bodies.Length}");
    }

    static void CaptureMirrorReflection(Scene scene, Camera camera, SceneRecord record, string step)
    {
        const string reflectionProperty = "_ReflectionTex";
        var mirror = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>())
            .Single(component => component && component.isActiveAndEnabled &&
                component.GetType().FullName == "UnityEngine.Rendering.Toon.Universal.Samples.MirrorReflection");
        var renderer = mirror.GetComponent<Renderer>();
        var material = renderer ? renderer.sharedMaterial : null;
        if (camera != Camera.main || !renderer || !renderer.enabled || !material || !material.HasProperty(reflectionProperty))
            throw new InvalidOperationException("MirrorTest requires its authored camera and active mirror material.");
        var originalTexture = material.GetTexture(reflectionProperty);
        var originalTarget = camera.targetTexture;
        var framing = new RenderTexture(640, 360, 24);
        try
        {
            camera.targetTexture = framing;
            // Render the main camera first so the mirror has the same lighting on a cold capture and on repeat.
            var warmup = new RenderPipeline.StandardRequest { destination = framing };
            if (!RenderPipeline.SupportsRenderRequest(camera, warmup))
                throw new InvalidOperationException("MirrorTest's authored camera does not support a render request.");
            using (var clock = SampleCaptureClock.Begin(camera))
                clock.Submit(camera, warmup);
            var reflectedCameras = new Dictionary<RenderTexture, MirrorReflectionCapture>();
            void ObserveReflection(ScriptableRenderContext context, Camera rendered)
            {
                if (rendered == camera || !rendered.targetTexture) return;
                reflectedCameras[rendered.targetTexture] = new MirrorReflectionCapture
                {
                    camera = rendered.name, near = rendered.nearClipPlane, far = rendered.farClipPlane,
                    radialCamera = rendered.GetComponents<Behaviour>().Any(component => component &&
                        component.isActiveAndEnabled && component.GetType().FullName == "Omni.RadialCamera"),
                    view = rendered.worldToCameraMatrix, projection = rendered.projectionMatrix,
                };
            }
            RenderPipelineManager.beginCameraRendering += ObserveReflection;
            try { mirror.GetType().GetMethod("Update", BindingFlags.Public | BindingFlags.Instance).Invoke(mirror, null); }
            finally { RenderPipelineManager.beginCameraRendering -= ObserveReflection; }
            var reflection = material.GetTexture(reflectionProperty) as RenderTexture;
            if (!reflection || !reflection.IsCreated())
                throw new InvalidOperationException("The authored mirror did not render a reflection texture.");
            string textureDirectory = Path.Combine(Output, "captures", (step ?? Step) + "-mirror-texture");
            Directory.CreateDirectory(textureDirectory);
            string textureFile = Path.Combine(textureDirectory, AssetDatabase.AssetPathToGUID(scene.path) + ".png");
            SamplePlayerAcceptance.WriteRenderTexturePng(reflection, textureFile);
            if (!reflectedCameras.TryGetValue(reflection, out var observation))
                observation = new MirrorReflectionCapture();
            observation.file = textureFile;
            observation.width = reflection.width;
            observation.height = reflection.height;
            record.mirrorReflectionTexture = observation;
            int before = record.captures.Count;
            var hidden = new SceneRecord { path = scene.path };
            var restored = new SceneRecord { path = scene.path };
            CaptureCamera(camera, record, step, 1f);
            material.SetTexture(reflectionProperty, Texture2D.blackTexture);
            CaptureCamera(camera, hidden, step + "-mirror-hidden", 1f);
            material.SetTexture(reflectionProperty, reflection);
            CaptureCamera(camera, restored, step + "-mirror-restored", 1f);
            if (record.captures.Count != before + 1 || hidden.captures.Count != 1 || restored.captures.Count != 1)
                throw new InvalidOperationException("MirrorTest reflection controls are incomplete.");
            record.fixedTimeCaptures.AddRange(hidden.fixedTimeCaptures);
            record.fixedTimeCaptures.AddRange(restored.fixedTimeCaptures);
        }
        finally
        {
            material.SetTexture(reflectionProperty, originalTexture);
            camera.targetTexture = originalTarget;
            UnityEngine.Object.DestroyImmediate(framing);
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

    [Serializable] sealed class FantasyFogControlReceipt
    {
        public string renderer;
        public string camera;
        public string heightShader;
        public string cubeShader;
        public string baseline;
        public List<string> controls = new List<string>();
        public List<SampleCaptureTiming> clocks = new List<SampleCaptureTiming>();
        public List<ProjectionCameraObservation> projections = new List<ProjectionCameraObservation>();
    }

    static void CaptureFantasyFogControls(Camera camera, SceneRecord record, string step)
    {
        const string rendererPath = "Assets/ThirdParty/FantasyKingdom/URP/Settings/Desktop Renderer.asset";
        var renderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererPath);
        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (!renderer || !pipeline || camera.name != "Physical Camera")
            throw new InvalidOperationException("The Fantasy fog control requires the authored desktop view.");
        int index = Array.IndexOf(pipeline.rendererDataList.ToArray(), renderer);
        var selected = camera.TryGetComponent<UniversalAdditionalCameraData>(out var data)
            ? data.scriptableRenderer : pipeline.scriptableRenderer;
        if (index < 0 || selected != pipeline.GetRenderer(index))
            throw new InvalidOperationException("The Fantasy camera is not using the authored desktop renderer.");
        var features = renderer.rendererFeatures.OfType<FullScreenPassRendererFeature>().ToArray();
        var height = features.Single(feature => feature && feature.name == "HeightFog");
        var cube = features.Single(feature => feature && feature.name == "CubeMapFog");
        if (!height.isActive || !cube.isActive || !height.passMaterial || !cube.passMaterial)
            throw new InvalidOperationException("Both authored Fantasy fog passes must be active for the comparison.");

        var receipt = new FantasyFogControlReceipt
        {
            renderer = rendererPath,
            camera = camera.name,
            heightShader = AssetDatabase.GetAssetPath(height.passMaterial.shader),
            cubeShader = AssetDatabase.GetAssetPath(cube.passMaterial.shader),
            baseline = record.captures.Last(),
        };
        void Capture(string condition, bool heightEnabled, bool cubeEnabled)
        {
            height.SetActive(heightEnabled);
            cube.SetActive(cubeEnabled);
            var control = new SceneRecord { path = record.path };
            CaptureCamera(camera, control, step + "-fantasy-fog-" + condition, 2f, projections: receipt.projections);
            receipt.controls.Add(control.captures.Single());
            receipt.clocks.Add(control.fixedTimeCaptures.Single());
        }
        try
        {
            Capture("height-off", false, true);
            Capture("cube-off", true, false);
            Capture("both-off", false, false);
            Capture("restored", true, true);
        }
        finally
        {
            height.SetActive(true);
            cube.SetActive(true);
        }
        File.WriteAllText(Path.Combine(Output, step + "-fantasy-fog-controls.json"), JsonUtility.ToJson(receipt, true));
    }

    static void CaptureProductionFoliageControls(Scene scene, Camera camera, SceneRecord record, string step)
    {
        var terrains = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Terrain>())
            .Where(terrain => terrain.enabled && terrain.drawTreesAndFoliage && terrain.terrainData &&
                (terrain.terrainData.detailPrototypes.Length > 0 || terrain.terrainData.treeInstanceCount > 0)).ToArray();
        if (terrains.Length == 0)
        {
            record.captureNotes.Add("Terrain foliage control unavailable: no enabled authored foliage.");
            return;
        }
        var hidden = new SceneRecord { path = scene.path };
        try
        {
            foreach (var terrain in terrains) terrain.drawTreesAndFoliage = false;
            CaptureAtFixedTimes(camera, hidden, step + "-terrain-foliage-hidden", 1f, 2f);
        }
        finally
        {
            foreach (var terrain in terrains) terrain.drawTreesAndFoliage = true;
        }
        var restored = new SceneRecord { path = scene.path };
        CaptureAtFixedTimes(camera, restored, step + "-terrain-foliage-restored", 1f, 2f);
        record.fixedTimeCaptures.AddRange(hidden.fixedTimeCaptures);
        record.fixedTimeCaptures.AddRange(restored.fixedTimeCaptures);
        record.terrainSurfaceObservations.AddRange(hidden.terrainSurfaceObservations);
        record.terrainSurfaceObservations.AddRange(restored.terrainSurfaceObservations);
    }

    static void CaptureRendererFeature(Scene scene, Camera camera, SceneRecord record, string step,
        string subject, string rendererPath, string featureType)
    {
        var renderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererPath);
        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (renderer == null || pipeline == null)
            throw new InvalidOperationException("The authored renderer is missing: " + rendererPath);
        int index = Array.IndexOf(pipeline.rendererDataList.ToArray(), renderer);
        var selected = camera.TryGetComponent<UniversalAdditionalCameraData>(out var data)
            ? data.scriptableRenderer : pipeline.scriptableRenderer;
        if (index < 0 || selected != pipeline.GetRenderer(index))
            throw new InvalidOperationException("The camera did not select the authored renderer: " + rendererPath);
        var feature = renderer.rendererFeatures.Single(value => value && value.GetType().Name == featureType);
        if (!feature.isActive)
            throw new InvalidOperationException("The authored renderer feature is inactive: " + featureType);

        int before = record.captures.Count;
        var hidden = new SceneRecord { path = scene.path };
        var restored = new SceneRecord { path = scene.path };
        CaptureCamera(camera, record, step, 1f);
        try
        {
            feature.SetActive(false);
            CaptureCamera(camera, hidden, step + "-" + subject + "-off", 1f);
        }
        finally { feature.SetActive(true); }
        CaptureCamera(camera, restored, step + "-" + subject + "-restored", 1f);
        if (record.captures.Count != before + 1 || hidden.captures.Count != 1 || restored.captures.Count != 1)
            throw new InvalidOperationException("Capture controls are incomplete: " + subject);
        record.fixedTimeCaptures.AddRange(hidden.fixedTimeCaptures);
        record.fixedTimeCaptures.AddRange(restored.fixedTimeCaptures);
    }

    static void CaptureGlitchFeatureOff(Scene scene, Camera camera, SceneRecord record, string step)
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
            var control = new SceneRecord { path = scene.path };
            CaptureAtFixedTimes(camera, control, step + "-glitch-off", 0.13f, 0.41f);
            record.fixedTimeCaptures.AddRange(control.fixedTimeCaptures);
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

        var cameraPosition = camera.transform.position;
        var thrusterPosition = trails[1].transform.position;
        var nearPosition = Vector3.Lerp(thrusterPosition, cameraPosition, 0.25f);
        if (Vector3.Dot(camera.transform.forward, thrusterPosition - nearPosition) <= camera.nearClipPlane)
            throw new InvalidOperationException("DistortTunnel near view would put the ThrusterTrail_B emitter inside the near plane.");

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
            camera.transform.position = nearPosition;
            CaptureFrames(record, step);
            foreach (var trail in trails)
                trail.forceRenderingOff = true;
            camera.transform.position = cameraPosition;
            CaptureFrames(trailsHidden, (step ?? Step) + "-trails-off");
            camera.transform.position = nearPosition;
            CaptureFrames(trailsHidden, (step ?? Step) + "-trails-off");
        }
        finally
        {
            camera.transform.position = cameraPosition;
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
        if (record.captures.Count != count + 4 || trailsHidden.captures.Count != 4)
            throw new InvalidOperationException("Two fixed-time captures per distance and their Trail controls are required for " + record.path);
        record.fixedTimeCaptures.AddRange(trailsHidden.fixedTimeCaptures);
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
            record.fixedTimeCaptures.AddRange(hidden.fixedTimeCaptures);
            record.fixedTimeCaptures.AddRange(restored.fixedTimeCaptures);
            record.captureNotes.Add("ShipSetup acceptance camera; the authored Scene has no Game camera");
        }
        finally { UnityEngine.Object.DestroyImmediate(view); }
    }

    static ProjectionCameraObservation ObserveProjectionCamera(
        ScriptableRenderer renderer, RenderingData data, string stage, string file, float seconds)
    {
        var camera = data.cameraData.camera;
        var probes = data.cullResults.visibleReflectionProbes;
        var names = new string[probes.Length];
        for (int i = 0; i < probes.Length; i++)
        {
            var probe = probes[i].reflectionProbe;
            names[i] = probe ? probe.gameObject.scene.path + "/" + probe.name : "";
        }
        var result = new ProjectionCameraObservation
        {
            stage = stage, file = file, seconds = seconds, camera = camera.name,
            renderer = renderer.GetType().Name, renderingMode = Get(renderer, "renderingModeActual")?.ToString(),
            pipeline = AssetDatabase.GetAssetPath(GraphicsSettings.currentRenderPipeline),
            cameraNear = camera.nearClipPlane, cameraFar = camera.farClipPlane,
            maxShadowDistance = data.cameraData.maxShadowDistance, projection = data.cameraData.GetProjectionMatrix(),
            culling = camera.cullingMatrix, visibleProbes = names, visibleLights = data.lightData.visibleLights.Length,
        };
        var driver = Find("Omni.RadialCamera");
        if (driver != null && camera.GetComponent(driver) is Behaviour radial && radial.isActiveAndEnabled)
            result.logicalFar = Get(radial, "EffectiveFarClip")?.ToString();
        var diagnostic = Find("Omni.Logical.OmniCullingDebug")?.GetMethod(
            "TryGetPendingProjectionClip", BindingFlags.Static | BindingFlags.NonPublic);
        if (diagnostic != null)
        {
            object[] args = { camera, null };
            if (diagnostic.Invoke(null, args) is true)
            {
                result.hasProjectionClip = true;
                result.authoredFar = (float)Get(args[1], "InputFar");
                result.appliedFar = (float)Get(args[1], "AppliedFar");
            }
        }
        return result;
    }

    static ToonLightingObservation ObserveFireflyLighting(RenderingData data, string stage, string file)
    {
        var camera = data.cameraData.camera;
        var renderers = camera.gameObject.scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Renderer>())
            .Where(renderer => renderer.enabled && !renderer.forceRenderingOff)
            .OrderBy(renderer => GlobalObjectId.GetGlobalObjectIdSlow(renderer).ToString(), StringComparer.Ordinal).ToArray();
        var visible = data.lightData.visibleLights;
        var lights = new string[visible.Length];
        for (int i = 0; i < lights.Length; i++)
        {
            var light = visible[i];
            var colour = light.finalColor.ToString("G9");
            var pose = light.localToWorldMatrix.ToString("G9");
            lights[i] = FormattableString.Invariant(
                $"{light.light?.name}|{light.lightType}|{colour}|{light.range:R}|{light.spotAngle:R}|{pose}|{light.light?.shadows}|{light.light?.shadowStrength:R}");
        }
        return new ToonLightingObservation
        {
            stage = stage, file = file, camera = camera.name, mainLightIndex = data.lightData.mainLightIndex,
            ambientMode = RenderSettings.ambientMode.ToString(), sun = RenderSettings.sun ? RenderSettings.sun.name : "",
            ambientSky = RenderSettings.ambientSkyColor, ambientEquator = RenderSettings.ambientEquatorColor,
            ambientGround = RenderSettings.ambientGroundColor, ambientIntensity = RenderSettings.ambientIntensity,
            reflectionIntensity = RenderSettings.reflectionIntensity, lights = lights,
            rendererPoses = renderers.Select(renderer =>
            {
                var pose = GlobalObjectId.GetGlobalObjectIdSlow(renderer) + "|" + renderer.localToWorldMatrix.ToString("G9");
                if (renderer is SkinnedMeshRenderer skinned)
                    pose += "|" + string.Join("|", skinned.bones.Select(bone => bone ? bone.localToWorldMatrix.ToString("G9") : ""));
                return pose;
            }).ToArray(),
            materialSlots = renderers.SelectMany(renderer => renderer.sharedMaterials.Select((material, slot) =>
            {
                var binding = GlobalObjectId.GetGlobalObjectIdSlow(renderer) + "|" + slot + "|";
                return material ? binding + GlobalObjectId.GetGlobalObjectIdSlow(material) + "|" + material.shader.name + "|" +
                    string.Join(",", material.shaderKeywords.OrderBy(keyword => keyword, StringComparer.Ordinal)) : binding;
            })).ToArray()
        };
    }

    static void ObserveTerrainSurfaces(Camera camera, SceneRecord record, string stage, string file)
    {
        const string patchPrefix = "Radial Terrain Patch ";
        const string detailPrefix = "Radial Terrain Detail ";
        var diagnostics = Find("Omni.RadialTerrainPatchRegistry")?.GetMethod("TryGetDiagnostics");
        var planes = GeometryUtility.CalculateFrustumPlanes(camera.cullingMatrix);
        var physicalView = camera.worldToCameraMatrix;
        var physicalCulling = camera.projectionMatrix * physicalView;
        var culling = camera.cullingMatrix;
        float matrixDelta = 0f;
        for (int i = 0; i < 16; ++i) matrixDelta = Mathf.Max(matrixDelta, Mathf.Abs(culling[i] - physicalCulling[i]));
        var terrains = camera.gameObject.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Terrain>());
        foreach (var terrain in terrains)
        {
            var material = terrain.materialTemplate;
            var entry = new TerrainSurfaceObservation
            {
                stage = stage, file = file, camera = camera.name, terrain = terrain.name,
                material = material ? AssetDatabase.GetAssetPath(material) : "",
                shader = material && material.shader ? material.shader.name : "",
                shaderAsset = material && material.shader ? AssetDatabase.GetAssetPath(material.shader) : "",
                graphTarget = material ? material.GetTag("ShaderGraphTargetId", false) : "",
                drawCameraPosition = camera.transform.position, drawNear = camera.nearClipPlane, drawFar = camera.farClipPlane,
                drawUsesPhysicalCulling = culling.Equals(physicalCulling), drawCullingMatrixMaxDelta = matrixDelta,
                drawSplitProjection = Shader.GetGlobalVector("_RadialGlobal_SplitProjection"),
                drawEyeRelative = Shader.GetGlobalVector("_RadialGlobal_EyeRelative"),
                drawLogicalNear = Shader.GetGlobalFloat("_RadialGlobal_LogicalNearClip"),
                nativeHeightmap = terrain.drawHeightmap, nativeFoliage = terrain.drawTreesAndFoliage,
                detailPrototypes = terrain.terrainData ? terrain.terrainData.detailPrototypes.Length : 0,
                backend = "Unregistered", patchPasses = Array.Empty<string>()
            };
            if (terrain.terrainData)
            {
                var bounds = terrain.terrainData.bounds;
                var center = terrain.transform.position + bounds.center;
                var extents = bounds.extents;
                entry.drawTerrainMaxEyeDepth = -physicalView.MultiplyPoint3x4(center).z +
                    Mathf.Abs(physicalView.m20) * extents.x + Mathf.Abs(physicalView.m21) * extents.y + Mathf.Abs(physicalView.m22) * extents.z;
            }
            object[] args = { terrain, null };
            if (diagnostics?.Invoke(null, args) is true)
            {
                entry.backend = Get(args[1], "State").ToString();
                entry.fault = Get(args[1], "FaultReason") as string;
                entry.registeredPatches = (int)Get(args[1], "PatchCount");
                entry.backendSuppressesNative = (bool)Get(args[1], "NativeHeightmapSuppressed");
            }

            var detailShaders = new HashSet<string>(StringComparer.Ordinal);
            bool diagnosticNormals = entry.shader.StartsWith("Hidden/OmniAcceptance/TerrainPixelNormals/", StringComparison.Ordinal);
            bool productNormals = Environment.GetCommandLineArgs().Contains("-acceptanceTerrainParallaxProduct") &&
                entry.graphTarget == "UniversalTerrainLitSubTarget" && terrain.drawInstanced &&
                material && material.IsKeywordEnabled(TerrainPixelNormalKeyword);
            var normalMap = diagnosticNormals || productNormals ? terrain.normalmapTexture : null;
            var normalBlock = normalMap ? new MaterialPropertyBlock() : null;
            if (normalMap)
            {
                entry.nativeNormalMapWidth = normalMap.width;
                entry.nativeNormalMapHeight = normalMap.height;
            }
            foreach (Transform child in terrain.transform)
            {
                if ((child.gameObject.hideFlags & HideFlags.DontSave) == 0 ||
                    !child.TryGetComponent<MeshRenderer>(out var patch)) continue;
                bool enabled = patch.enabled && !patch.forceRenderingOff && patch.gameObject.activeInHierarchy;
                if (child.name.StartsWith(detailPrefix, StringComparison.Ordinal))
                {
                    entry.detailMeshes++;
                    if (enabled) entry.enabledDetailMeshes++;
                    if (patch.sharedMaterial && patch.sharedMaterial.shader) detailShaders.Add(patch.sharedMaterial.shader.name);
                    continue;
                }
                if (!child.name.StartsWith(patchPrefix, StringComparison.Ordinal)) continue;
                entry.meshPatches++;
                if (!enabled) continue;
                entry.enabledPatches++;
                if (normalBlock != null)
                {
                    patch.GetPropertyBlock(normalBlock);
                    string keyword = diagnosticNormals ? TerrainPixelNormalKeyword : "ENABLE_TERRAIN_PERPIXEL_NORMAL";
                    if (patch.sharedMaterial && patch.sharedMaterial.IsKeywordEnabled(keyword) &&
                        normalBlock.GetTexture(TerrainNormalMap) == normalMap &&
                        normalBlock.GetVector(TerrainHeightmapRecipSize) == TerrainNormalTextureSize(normalMap.width))
                        entry.nativeNormalMapBindings++;
                }
                if ((camera.cullingMask & (1 << patch.gameObject.layer)) != 0 &&
                    GeometryUtility.TestPlanesAABB(planes, patch.bounds)) entry.frustumCandidates++;
                if (entry.patchShader == null && patch.sharedMaterial is Material patchMaterial && patchMaterial.shader)
                {
                    entry.patchShader = patchMaterial.shader.name;
                    entry.patchShaderAsset = AssetDatabase.GetAssetPath(patchMaterial.shader);
                    entry.patchMeshInstancing = patchMaterial.enableInstancing;
                    entry.patchPasses = Enumerable.Range(0, patchMaterial.passCount).Select(patchMaterial.GetPassName).ToArray();
                }
            }
            entry.detailShaders = detailShaders.OrderBy(name => name, StringComparer.Ordinal).ToArray();
            record.terrainSurfaceObservations.Add(entry);
        }
    }

    static void CaptureCamera(Camera camera, SceneRecord record, string step, float shaderTime = SampleCaptureClock.DefaultTime,
        string preset = null, List<ProjectionCameraObservation> projections = null)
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
            string stage = step ?? Step;
            string presetSuffix = preset == null ? "" : "-" + string.Concat(preset.Select(ch =>
                Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
            string name = AssetDatabase.AssetPathToGUID(record.path) + "-" + record.captures.Count + presetSuffix + ".png";
            SampleCaptureTiming clockReceipt;
            using (var clock = SampleCaptureClock.Begin(camera, shaderTime))
            {
                var projectionObservations = projections ?? (record.path == OasisScene ? record.oasisCameraObservations : null);
                if (projectionObservations != null)
                    clock.ObservePrimaryCamera = (renderer, data) => projectionObservations.Add(
                        ObserveProjectionCamera(renderer, data, stage, name, shaderTime));
                bool observeFog = record.path == UrpFogSampleScene || record.path == UrpFogTransparentScene;
                var observedCameras = observeFog ? new HashSet<Camera>() : null;
                void ObserveFogRenderer(ScriptableRenderContext context, Camera rendered)
                {
                    if ((rendered != camera && rendered.targetTexture != request.destination) || !observedCameras.Add(rendered) ||
                        GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline)
                        return;
                    rendered.TryGetComponent<UniversalAdditionalCameraData>(out var data);
                    var selected = data ? data.scriptableRenderer : pipeline.scriptableRenderer;
                    var observation = new FogCameraRenderObservation
                    {
                        stage = stage, camera = rendered.name, renderType = data ? data.renderType.ToString() : "Base",
                        shaderTime = shaderTime,
                    };
                    var renderers = pipeline.renderers;
                    var assets = pipeline.rendererDataList;
                    for (int index = 0; selected != null && index < Math.Min(renderers.Length, assets.Length); index++)
                    {
                        if (!ReferenceEquals(renderers[index], selected)) continue;
                        observation.rendererIndex = index;
                        observation.rendererAssetPath = AssetDatabase.GetAssetPath(assets[index]);
                        break;
                    }
                    record.urpFogCameraRenderers.Add(observation);
                }
                if (observeFog) RenderPipelineManager.beginCameraRendering += ObserveFogRenderer;
                try
                {
                    clock.Submit(camera, request);
                    if (record.path == TerrainUrpScene || record.path == ProductionReadyScene)
                        clock.ObservePrimaryCamera = (_, rendering) =>
                            ObserveTerrainSurfaces(rendering.cameraData.camera, record, stage, name);
                    if (record.path.StartsWith(ToonSceneRoot, StringComparison.Ordinal))
                    {
                        clock.ObservePrimaryCamera = (renderer, data) =>
                        {
                            record.toonCameraObservations.Add(ObserveProjectionCamera(renderer, data, stage, name, shaderTime));
                            if (record.path == ToonFireflyScene)
                                record.fireflyLightingObservations.Add(ObserveFireflyLighting(data, stage, name));
                        };
                    }
                    clock.Submit(camera, request);
                }
                finally
                {
                    if (observeFog) RenderPipelineManager.beginCameraRendering -= ObserveFogRenderer;
                }
                clockReceipt = clock.Receipt(stage, name, 2);
            }
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, 640, 360), 0, 0);
            texture.Apply();
            string directory = Path.Combine(Output, "captures", stage);
            string file = Path.Combine(directory, name);
            WriteCaptureFile(file, texture.EncodeToPNG());
            record.captures.Add(file);
            record.fixedTimeCaptures.Add(clockReceipt);
            string timeNote = "; shaderTimeSeconds=" + shaderTime.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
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

    static void BakeWaterResources()
    {
        Find("BuildSamples")?.GetMethod("BakeWaterResources", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null);
    }

    // 隔離した試験プロジェクトのビルドだけに適用する。通常の受入では設定に触れない。
    static string StandardBrgMode()
    {
        const string option = "-acceptanceStandardBrg";
        int count = Environment.GetCommandLineArgs().Count(arg => arg == option);
        if (count == 0) return null;
        string mode = Arg(option);
        if (count != 1 || Step != "build-standard" || mode is not ("on" or "off"))
            throw new ArgumentException("Use -acceptanceStandardBrg on|off once with build-standard.");
        return mode;
    }

    static UnityEditor.Build.Reporting.BuildReport BuildWithStandardBrg(BuildPlayerOptions options, string mode)
    {
        if (mode == null) return BuildPipeline.BuildPlayer(options);
        var type = Find("Omni.Editor.State.OmniEditorSettings") ??
            throw new InvalidOperationException("Omni Editor settings unavailable.");
        object settings = type.GetProperty("instance", BindingFlags.Public | BindingFlags.Static |
            BindingFlags.FlattenHierarchy)?.GetValue(null) ?? throw new InvalidOperationException("Missing settings instance.");
        var property = type.GetProperty("StandardWindowsPlayerBrg", BindingFlags.Instance | BindingFlags.NonPublic) ??
            throw new MissingMemberException(type.FullName, "StandardWindowsPlayerBrg");
        bool original = (bool)property.GetValue(settings);
        try
        {
            property.SetValue(settings, mode == "on");
            if ((bool)property.GetValue(settings) != (mode == "on"))
                throw new InvalidOperationException("Standard BRG setting was not applied.");
            return BuildPipeline.BuildPlayer(options);
        }
        finally
        {
            property.SetValue(settings, original);
            if ((bool)property.GetValue(settings) != original)
                throw new InvalidOperationException("Standard BRG setting was not restored.");
        }
    }

    /// <summary>明示した全Sceneでビルドを試し、失敗Sceneを黙って除外しない。</summary>
    public static void Build()
    {
        Directory.CreateDirectory(Output);
        AssertAcceptanceIsolation();
        string standardBrgMode = StandardBrgMode();
        EnsurePipeline();
        // サンプル既存の公開ビルド準備を維持する（Water の Editor 専用参照を Player へ保存）。
        BakeWaterResources();
        string[] paths = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
            .Select(AssetDatabase.GUIDToAssetPath).Where(p => Exclusion(p) == null).OrderBy(p => p).ToArray();
        if (Environment.GetCommandLineArgs().Contains("-acceptanceTerrainBenchmark"))
        {
            paths = new[] { paths.Single(path => path == TerrainUrpScene) };
            PlayerSettings.enableFrameTimingStats = true;
        }
        if (Arg("-acceptanceBuildOrder") == "authored")
        {
            var eligible = new HashSet<string>(paths, StringComparer.Ordinal);
            paths = EditorBuildSettings.scenes.Where(scene => scene.enabled && eligible.Contains(scene.path))
                .Select(scene => scene.path).Concat(paths).Distinct(StringComparer.Ordinal).ToArray();
        }
        string fantasyLoader = paths.SingleOrDefault(path => path == SamplePlayerAcceptance.FantasyLoaderScene
            || (path == SamplePlayerAcceptance.FantasyOriginalLoaderScene
                && AssetDatabase.AssetPathToGUID(path) == "a2bcfd0088dab57498427eb47330d215"));
        if (fantasyLoader != null)
        {
            string fantasyDemo = SamplePlayerAcceptance.FantasyDemoForLoader(fantasyLoader, originalFantasy: true);
            if (!paths.Contains(fantasyDemo))
                throw new InvalidOperationException("Fantasy Loader requires its Demo scene in the build.");
            // RuntimeLoader additively loads every scene after index zero.
            paths = new[] { fantasyLoader }.Concat(paths.Where(path => path != fantasyLoader)).ToArray();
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
            if (radial && standardBrgMode != null)
                throw new InvalidOperationException("The requested standard BRG comparison requires a standard build.");
            if (radial)
            {
                // Managerの全体生成と同じ公開入口。batchmodeでは遅延準備を待たず、全Build Sceneを明示準備する。
                Find("Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration")
                    .GetMethod("GenerateSidecars", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
            }
        }
        string executable = Path.Combine(Output, Step + "-binaries", "Sample.exe");
        if (paths.Contains(WaterScene))
        {
            const string fixture = "Assets/OmniAcceptance/Resources/OmniAcceptanceWaterOccluder.mat";
            bool expectRadial = Step != "build-standard";
            var shader = WaterOcclusionShader(expectRadial);
            Directory.CreateDirectory(Path.GetDirectoryName(fixture));
            var mat = AssetDatabase.LoadAssetAtPath<Material>(fixture);
            if (!mat) AssetDatabase.CreateAsset(new Material(shader), fixture);
            else { mat.shader = shader; EditorUtility.SetDirty(mat); }
            // The original water sample creates its instanced material at runtime. Preserve its
            // standard variant for the reference build. The radial build uses the product binding.
            const string surfacePath = "Assets/OmniAcceptance/Resources/OmniAcceptanceWaterSurface.mat";
            var surfaceMaterial = AssetDatabase.LoadAssetAtPath<Material>(surfacePath);
            if (expectRadial)
            {
                if (surfaceMaterial && !AssetDatabase.DeleteAsset(surfacePath))
                    throw new IOException("Could not remove the standard-only water build fixture.");
            }
            else
            {
                var surface = Shader.Find("Boat Attack/Water");
                if (!surface) throw new InvalidOperationException("Missing original water surface shader.");
                if (!surfaceMaterial)
                {
                    surfaceMaterial = new Material(surface);
                    AssetDatabase.CreateAsset(surfaceMaterial, surfacePath);
                }
                surfaceMaterial.shader = surface;
                surfaceMaterial.enableInstancing = true;
                EditorUtility.SetDirty(surfaceMaterial);
            }
            AssetDatabase.SaveAssets();
        }
        using var terrainBuild = Environment.GetCommandLineArgs().Contains("-acceptanceTerrainFixedBuild")
            ? BeginFixedTerrainBuild(paths.Single()) : null;
        var report = BuildWithStandardBrg(new BuildPlayerOptions
        { scenes = paths, locationPathName = executable, target = BuildTarget.StandaloneWindows64,
            options = Environment.GetCommandLineArgs().Contains("-acceptanceTerrainBenchmark") ? BuildOptions.Development : BuildOptions.None }, standardBrgMode);
        var summary = report.summary;
        string terrainRuntimeSha256 = null;
        if (Environment.GetCommandLineArgs().Contains("-acceptanceTerrainBenchmark"))
        {
            var packageRoot = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(
                "Packages/com.alonecraft.omni/Runtime/Render/RadialGlobalRenderSystem.cs").resolvedPath;
            using var hash = SHA256.Create();
            using var input = File.OpenRead(Path.Combine(packageRoot, "Runtime/Render/RadialGlobalRenderSystem.cs"));
            terrainRuntimeSha256 = BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        }
        File.WriteAllText(Path.Combine(Output, Step + ".json"), JsonUtility.ToJson(new BuildRecord
        { result = summary.result.ToString(), errors = summary.totalErrors, warnings = summary.totalWarnings,
          target = summary.platform.ToString(), unity = Application.unityVersion,
          executable = executable, scenes = paths, radialPreparation = radial, terrainRuntimeSha256 = terrainRuntimeSha256,
          standardBrgRequested = standardBrgMode, buildPipelineSeconds = summary.totalTime.TotalSeconds }, true));
        EditorApplication.Exit(summary.result == BuildResult.Succeeded && summary.totalErrors == 0 ? 0 : 1);
    }
    [Serializable] public class BuildRecord
    { public string result, target, unity, terrainRuntimeSha256, standardBrgRequested; public int errors; public int warnings; public string executable; public string[] scenes; public bool radialPreparation; public double buildPipelineSeconds; }
}
