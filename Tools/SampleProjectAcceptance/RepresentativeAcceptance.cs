using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni;
using Omni.Converter;
using Omni.Converter.Guarantees;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

// Installed only after the disposable project has a Core package dependency.
public static class RepresentativeAcceptance
{
    public static void ValidateReportedIssue()
    {
        SampleAcceptance.AssertAcceptanceIsolation();
        // 旧配布物の検査にも同じハーネスを使うため、登録ケースがある時だけ入口を解決します。
        var api = Type.GetType("Omni.Editor.Manager.Issues.OmniIssueValidation, Omni.Manager", true);
        api.GetMethod("ValidateReproduction").Invoke(null, null);
    }

    private const string Urp = "Packages/com.unity.render-pipelines.universal/";
    private const string Lit = Urp + "Shaders/Lit.shader";
    private const string Fixture = "Assets/OmniAcceptance/Representative";
    private const int Size = 256;
    private static readonly string[] Sources =
    {
        Urp + "Shaders/Terrain/TerrainLit.shader",
        Urp + "Shaders/Nature/SpeedTree7.shader",
        Urp + "Shaders/Nature/SpeedTree7Billboard.shader",
        Urp + "Shaders/Nature/SpeedTree8.shader",
        Urp + "Shaders/BakedLit.shader",
        Urp + "Shaders/Particles/ParticlesLit.shader",
        Urp + "Shaders/Particles/ParticlesSimpleLit.shader",
        Urp + "Shaders/Particles/ParticlesUnlit.shader"
    };

    [Serializable]
    private sealed class Report
    {
        public string unity;
        public string urp;
        public string urpPath;
        public string urpSource;
        public string packageRoot;
        public bool isolatedConverter;
        public bool passed;
        public string[] converterAssemblies;
        public string[] compiledConverterAssemblies;
        public string selectedUrpRule;
        public string selectedUrpMatch;
        public List<string> checks = new List<string>();
        public List<string> errors = new List<string>();
    }

    [Serializable]
    private sealed class AssemblyDefinition
    {
        public string name = "";
        public string[] includePlatforms = Array.Empty<string>();
        public string[] defineConstraints = Array.Empty<string>();
        public VersionDefinition[] versionDefines = Array.Empty<VersionDefinition>();
    }

    [Serializable]
    private sealed class VersionDefinition
    {
        public string name = "";
        public string define = "";
    }

    private static string Output
    {
        get
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-acceptanceOutput");
            if (index < 0 || index + 1 >= args.Length)
                throw new InvalidOperationException("Missing -acceptanceOutput.");
            return args[index + 1];
        }
    }

    public static void EnvironmentProbe() => Run("environment", report =>
    {
        var definitions = Directory.GetFiles(report.packageRoot, "*.asmdef", SearchOption.AllDirectories)
            .Select(path => JsonUtility.FromJson<AssemblyDefinition>(File.ReadAllText(path)))
            .Where(definition => definition.name.Contains("Converter"))
            .ToArray();
        report.converterAssemblies = definitions.Select(definition => definition.name).ToArray();
        var loaded = new HashSet<string>(AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name));
        report.compiledConverterAssemblies = report.converterAssemblies.Where(loaded.Contains).ToArray();
        report.isolatedConverter = definitions.Length > 0 && report.compiledConverterAssemblies.Length == 1
            && definitions.All(IsVersionConstrained);
        if (OmniConversionRuleRegistry.TryClassify(Lit, out var item))
        {
            var selection = OmniConversionRuleRegistry.Select(item);
            report.selectedUrpRule = selection.Rule?.Id;
            report.selectedUrpMatch = selection.Match.ToString();
        }
        report.checks.Add("Zero converter providers: NotRun");
        report.checks.Add("Multiple converter providers: NotRun");
        report.checks.Add("Unsupported environment Editor notice: NotRun");
    });

    private static bool IsVersionConstrained(AssemblyDefinition definition)
    {
        if (definition.includePlatforms == null || !definition.includePlatforms.SequenceEqual(new[] { "Editor" })
            || definition.versionDefines == null || definition.defineConstraints == null)
            return false;
        return new[] { "Unity", "com.unity.render-pipelines.universal" }.All(resource =>
            definition.versionDefines.Any(version => version.name == resource
                && definition.defineConstraints.Contains(version.define)));
    }

    public static void Shaders() => Run("shaders", report =>
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SampleAcceptance.EnsurePipeline();
        InitializeShaderPipeline();
        Directory.CreateDirectory(Fixture);
        AssetDatabase.Refresh();
        var renderers = new List<Renderer>();
        var originals = new List<Material>();
        Terrain terrain = null;
        foreach (string source in Sources)
        {
            try
            {
                Compile(Generate(source), source, report);
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(source);
                Require(shader != null, "Missing source Shader: " + source);
                var material = new Material(shader);
                AssetDatabase.CreateAsset(material, Fixture + "/" + Path.GetFileNameWithoutExtension(source) + ".mat");
                originals.Add(material);
                if (source.Contains("/Terrain/"))
                {
                    var data = new TerrainData { heightmapResolution = 33, size = new Vector3(10, 1, 10) };
                    AssetDatabase.CreateAsset(data, Fixture + "/Terrain.asset");
                    terrain = Terrain.CreateTerrainGameObject(data).GetComponent<Terrain>();
                    terrain.materialTemplate = material;
                }
                else
                {
                    var renderer = GameObject.CreatePrimitive(PrimitiveType.Quad).GetComponent<Renderer>();
                    renderer.sharedMaterial = material;
                    renderers.Add(renderer);
                }
            }
            catch (InvalidOperationException error)
            {
                report.errors.Add(error.Message);
            }
        }
        try
        {
            string ssao = OmniShaderGenerator.GenerateSsao();
            Require(!string.IsNullOrEmpty(ssao), "SSAO/GTAO generation failed");
            Compile(AssetDatabase.LoadAssetAtPath<Shader>(ssao), "SSAO/GTAO", report);
        }
        catch (InvalidOperationException error)
        {
            report.errors.Add(error.Message);
        }

        // Do not claim restoration if generation itself failed.
        if (report.errors.Count != 0)
            return;
        Shader[] originalShaders = originals.Select(material => material.shader).ToArray();
        var converted = OmniMaterialShaderSwitchService.Apply(OmniMaterialShaderSwitchService.PrepareLoadedScenes());
        Require(converted.Succeeded, "Representative material conversion failed: " + converted.Reason);
        Require(terrain != null && terrain.materialTemplate.shader != originalShaders[0]
            && renderers.Select((renderer, index) => renderer.sharedMaterial.shader != originalShaders[index + 1]).All(x => x),
            "Representative materials did not switch");
        var restored = OmniMaterialShaderSwitchService.RevertLoadedScenes(false);
        Require(restored.Succeeded, "Representative restoration failed: " + restored.Reason);
        Require(terrain.materialTemplate == originals[0] && originals.Select(m => m.shader).SequenceEqual(originalShaders)
            && renderers.Select(renderer => renderer.sharedMaterial).SequenceEqual(originals.Skip(1)),
            "Representative material or Shader identity did not round-trip");
        report.checks.Add("Original Terrain and Renderer Material and Shader references restored");
    });

    private static Shader Generate(string source)
    {
        string output = OmniShaderGenerator.Generate(source);
        Require(!string.IsNullOrEmpty(output), "Generation failed: " + source);
        return AssetDatabase.LoadAssetAtPath<Shader>(output);
    }

    private static void InitializeShaderPipeline()
    {
        var cameraObject = new GameObject("Representative Shader Pipeline");
        var texture = RenderTexture.GetTemporary(32, 32, 24);
        try
        {
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            var request = new RenderPipeline.StandardRequest { destination = texture };
            Require(RenderPipeline.SupportsRenderRequest(camera, request), "StandardRequest unavailable");
            RenderPipeline.SubmitRenderRequest(camera, request);
        }
        finally
        {
            RenderTexture.ReleaseTemporary(texture);
            Object.DestroyImmediate(cameraObject);
        }
    }

    private static void CompileFacePlane(Shader shader, ShaderData.Subshader expected, string name, Report report)
    {
        // CompileVariant の D3D 指定では Face Plane の DXC / barycentrics パスが診断なしで失敗する。
        // D3D12 が選んだ同じ SubShader の各パスを Unity の通常描画経路でコンパイルする。
        var material = new Material(shader);
        try
        {
            Require(material.GetTag("OmniRadialDepth", false) == "FacePlane" &&
                material.passCount == expected.PassCount, name + ": D3D12 did not select the Face Plane SubShader");
            Require(material.passCount > 0, name + ": no Face Plane passes to compile");
            for (int index = 0; index < material.passCount; index++)
            {
                string pass = material.GetPassName(index);
                Require(pass == expected.GetPass(index).Name, name + ": Face Plane pass order differs");
                ShaderUtil.CompilePass(material, index, true);
                string label = name + " FacePlane D3D12 pass " + index + " " + pass;
                if (ShaderUtil.IsPassCompiled(material, index)) report.checks.Add(label);
                else report.errors.Add(label + ": pass did not compile");
            }
        }
        finally
        {
            Object.DestroyImmediate(material);
        }
    }

    private static void Compile(Shader shader, string name, Report report)
    {
        Require(shader != null && shader.isSupported, "Unsupported generated Shader: " + name);
        Require(OmniUrpSubshader.TryGet(shader, out ShaderData.Subshader subshader),
            "No URP SubShader: " + name);
        Require(SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12,
            "Representative Shader compilation requires the D3D12 profile");
        if (subshader.FindTagValue(new ShaderTagId("OmniRadialDepth")).name == "FacePlane")
            CompileFacePlane(shader, subshader, name, report);
        else
            CompileVariants(subshader, name, report);
        foreach (var message in ShaderUtil.GetShaderMessages(shader))
        {
            if (message.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                report.errors.Add(name + ": " + message.message);
        }
    }

    private static void CompileVariants(ShaderData.Subshader subshader, string name, Report report)
    {
        int compiledStages = 0;
        for (int passIndex = 0; passIndex < subshader.PassCount; passIndex++)
        {
            ShaderData.Pass pass = subshader.GetPass(passIndex);
            foreach (ShaderType stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
            {
                if (!pass.HasShaderStage(stage))
                    continue;
                string[][] variants = stage == ShaderType.Fragment && pass.Name == "SSAO_Occlusion"
                    ? new[]
                    {
                        new[] { "_BLUE_NOISE", "_SOURCE_DEPTH_NORMALS", "_SAMPLE_COUNT_MEDIUM" },
                        new[] { "_BLUE_NOISE", "_SOURCE_DEPTH_NORMALS", "_SAMPLE_COUNT_MEDIUM", "_GTAO_MODE" }
                    }
                    : new[] { Array.Empty<string>() };
                foreach (string[] keywords in variants)
                {
                    var compiled = pass.CompileVariant(stage, keywords,
                        ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                    compiledStages++;
                    string label = name + " pass " + passIndex + " " + pass.Name + " " + stage
                        + " keywords=[" + string.Join(",", keywords) + "]";
                    if (compiled.Success)
                        report.checks.Add(label);
                    else
                    {
                        var errors = compiled.Messages
                            .Where(message => message.severity == ShaderCompilerMessageSeverity.Error)
                            .Select(message => message.message).ToArray();
                        report.errors.Add(label + ": " + (errors.Length == 0
                            ? "compilation failed without a diagnostic"
                            : string.Join("; ", errors)));
                    }
                }
            }
        }
        Require(compiledStages > 0, "No URP Shader stages compiled: " + name);
    }

    public static void Render() => Run("render", report =>
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SampleAcceptance.EnsurePipeline();
        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        Require(pipeline != null && pipeline.supportsMainLightShadows, "Main-light shadows must be supported");
        pipeline.shadowDistance = Mathf.Max(pipeline.shadowDistance, 140f);
        QualitySettings.shadows = UnityEngine.ShadowQuality.All;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(.43f, .5f, .6f);
        RenderSettings.fogStartDistance = 2;
        RenderSettings.fogEndDistance = 180;
        var light = new GameObject("Sun").AddComponent<Light>();
        light.type = LightType.Directional;
        light.shadows = LightShadows.Soft;
        light.transform.rotation = Quaternion.Euler(50, -35, 0);
        RenderSettings.sun = light;
        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.enabled = false;
        camera.farClipPlane = 180;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = RenderSettings.fogColor;
        var target = GameObject.CreatePrimitive(PrimitiveType.Cube).GetComponent<Renderer>();
        target.transform.position = Vector3.up;
        target.transform.localScale = new Vector3(1.8f, 2f, 1.8f);
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane).GetComponent<Renderer>();
        ground.transform.localScale = new Vector3(10, 1, 10);
        var source = AssetDatabase.LoadAssetAtPath<Shader>(Lit);
        Require(source != null, "Missing URP Lit");
        target.sharedMaterial = new Material(source) { color = new Color(.2f, .7f, .25f) };
        ground.sharedMaterial = new Material(source) { color = new Color(.6f, .5f, .35f) };
        Place(camera, 5);
        Color32[] native = Pair("01-standard-near", camera, target, report);
        // 通常画像の比較とは別に、標準と Omni の両方で影と霧の寄与を観測する。
        RequireEffect("01-standard-near-shadow-off", camera, native,
            () => light.shadows = LightShadows.None, () => light.shadows = LightShadows.Soft, report);
        Place(camera, 100);
        Color32[] nativeFar = Pair("reference-standard-100m", camera, target, report);
        RequireEffect("reference-standard-100m-fog-off", camera, nativeFar,
            () => RenderSettings.fog = false, () => RenderSettings.fog = true, report);
        Shader radialShader = Generate(Lit);
        target.sharedMaterial.shader = radialShader;
        ground.sharedMaterial.shader = radialShader;
        Place(camera, 5);
        var logicalObjects = new[] { target.transform, ground.transform, camera.transform, light.transform }
            .Select(item =>
            {
                var logical = item.GetComponent<Omni.Logical.Transform>()
                    ?? item.gameObject.AddComponent<Omni.Logical.Transform>();
                Require(logical.CaptureFromTransform(item), "Initial logical pose could not be set");
                return logical;
            }).ToArray();
        var radial = RadialCamera.GetOrAdd(camera);
        Require(radial != null && radial.enabled, "Radial Camera did not activate");
        var near = Pair("02-omni-near", camera, target, report);
        RequireEffect("02-omni-near-shadow-off", camera, near,
            () => light.shadows = LightShadows.None, () => light.shadows = LightShadows.Soft, report);
        Place(camera, 100);
        var far = Pair("03-omni-100m", camera, target, report);
        RequireEffect("03-omni-100m-fog-off", camera, far,
            () => RenderSettings.fog = false, () => RenderSettings.fog = true, report);
        Place(camera, 5);
        Require(Omni.Logical.Scalar.TryFromDouble(1e21, out var huge), "Logical 1e21 is unavailable");
        var offset = new Omni.Logical.Vector3(huge, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
        foreach (var logical in logicalObjects)
        {
            Require(Omni.Logical.Vector3.TryAdd(logical.LocalPosition, offset, out var shifted),
                "Logical translation could not be applied");
            logical.LocalPosition = shifted;
            logical.SyncUnityTransform();
        }
        var distant = Pair("04-omni-1e21", camera, target, report);
        Compare("standard/Omni near", native, near, report);
        Compare("standard/Omni 100m", nativeFar, far, report);
        Compare("Omni near/1e21", near, distant, report);
    });

    private static void Place(Camera camera, float distance)
    {
        Vector3 position = Vector3.up + new Vector3(0, .35f, -1).normalized * distance;
        Quaternion rotation = Quaternion.LookRotation(Vector3.up - position, Vector3.up);
        if (camera.TryGetComponent<Omni.Logical.Transform>(out var logical))
        {
            Require(camera.transform.parent == null, "Representative camera must be a root object");
            Require(Omni.Logical.Scalar.TryFromFloat(position.x, out var x), "Camera logical X could not be set");
            Require(Omni.Logical.Scalar.TryFromFloat(position.y, out var y), "Camera logical Y could not be set");
            Require(Omni.Logical.Scalar.TryFromFloat(position.z, out var z), "Camera logical Z could not be set");
            Require(Omni.Logical.Quaternion.TryFromFloat4(rotation.x, rotation.y, rotation.z, rotation.w,
                    out var logicalRotation), "Camera logical rotation could not be set");
            logical.LocalPosition = new Omni.Logical.Vector3(x, y, z);
            logical.LocalRotation = logicalRotation;
            logical.SyncUnityTransform();
        }
        else
        {
            camera.transform.SetPositionAndRotation(position, rotation);
        }
        // Equal framing keeps the distant target large enough for the presence control.
        camera.fieldOfView = 2 * Mathf.Atan(2.5f / distance) * Mathf.Rad2Deg;
    }

    private static Color32[] Pair(string name, Camera camera, Renderer target, Report report)
    {
        RadialGlobalRenderSystem.MarkDirty();
        Color32[] visible = Capture(name, camera);
        try
        {
            target.enabled = false;
            RadialGlobalRenderSystem.MarkDirty();
            Color32[] control = Capture(name + "-target-off", camera);
            int pixels = Difference(visible, control);
            report.checks.Add(name + " target-on vs target-off RGB>16 pixels=" + pixels);
            Require(pixels > 16, name + ": target presence was not proven");
        }
        finally
        {
            target.enabled = true;
            RadialGlobalRenderSystem.MarkDirty();
        }
        return visible;
    }

    private static void RequireEffect(string name, Camera camera, Color32[] withEffect, Action disable, Action restore, Report report)
    {
        disable();
        try
        {
            RadialGlobalRenderSystem.MarkDirty();
            int pixels = Difference(withEffect, Capture(name, camera));
            report.checks.Add(name + " effect-on vs effect-off RGB>16 pixels=" + pixels);
            Require(pixels > 16, name + ": the condition did not change the image sufficiently");
        }
        finally
        {
            restore();
            RadialGlobalRenderSystem.MarkDirty();
        }
    }

    private static Color32[] Capture(string name, Camera camera)
    {
        var texture = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGB32);
        var image = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        var previous = RenderTexture.active;
        try
        {
            var request = new RenderPipeline.StandardRequest { destination = texture };
            Require(RenderPipeline.SupportsRenderRequest(camera, request), "StandardRequest unavailable");
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture.active = texture;
            image.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            File.WriteAllBytes(Path.Combine(Output, name + ".png"), image.EncodeToPNG());
            return image.GetPixels32();
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(texture);
            Object.DestroyImmediate(image);
        }
    }

    private static int Difference(Color32[] left, Color32[] right)
    {
        return left.Zip(right, (a, b) => Math.Max(Math.Abs(a.r - b.r),
            Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)))).Count(value => value > 16);
    }

    private static void Compare(string name, Color32[] left, Color32[] right, Report report)
    {
        int count = Difference(left, right);
        report.checks.Add(name + " RGB>16 pixels=" + count);
        if (count != 0)
            report.errors.Add(name + " differs by more than 16 in " + count + " pixels");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Run(string stage, Action<Report> action)
    {
        var urp = PackageInfo.FindForAssetPath(Urp + "package.json");
        var core = PackageInfo.FindForAssetPath("Packages/com.omni.rendering/package.json");
        var report = new Report { unity = Application.unityVersion, urp = urp?.version,
            urpPath = urp?.resolvedPath, urpSource = urp?.source.ToString(), packageRoot = core?.resolvedPath };
        Application.LogCallback observe = (message, stack, type) =>
        {
            if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception)
                report.errors.Add(message);
        };
        Directory.CreateDirectory(Output);
        Application.logMessageReceived += observe;
        try
        {
            SampleAcceptance.AssertAcceptanceIsolation();
            Require(urp != null && core != null, "Resolved URP or Core package is missing");
            action(report);
        }
        catch (Exception error)
        {
            report.errors.Add(error.ToString());
        }
        finally
        {
            Application.logMessageReceived -= observe;
            report.passed = report.errors.Count == 0;
            File.WriteAllText(Path.Combine(Output, stage + ".json"), JsonUtility.ToJson(report, true));
            EditorApplication.Exit(report.passed ? 0 : 1);
        }
    }
}
