using System;
using System.Collections.Generic;
using System.Linq;
using Omni.Converter;
using Omni.Converter.Guarantees;
using Omni.Editor.Build;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Issues
{
    /// <summary>外部用には列挙値、数値、報告内の匿名識別子だけを出力します。</summary>
    internal static class OmniIssueDiagnostics
    {
        [Serializable] internal sealed class EnvironmentData
        {
            public string unity, urp, coreRp, omni, converterBuild, omniBuild, os, gpu, api, colorSpace, method;
            public string[] conversionRules;
            public int width, height, qualityIndex, frame, errorsDuringCapture, warningsDuringCapture;
            public long comparisonGeneration;
            public bool standardMayClip;
            public CameraData standard, logarithmic;
            public CaptureLogGroup[] captureLog;
            public string logScope = "capture interval only; message text and stacks excluded";
            public string passObservation = "configured renderer features only; executed pass sequence unavailable";
        }

        [Serializable] internal sealed class CaptureLogGroup
        {
            public string category;
            public int warnings, errors;
        }

        // 描画コールバックの自由文は外へ出さず、既知の語だけで件数を分類します。
        internal static string LogCategory(string message)
        {
            foreach (string term in new[] { "Shader", "RenderGraph", "RenderPass", "Decal", "Shadow", "Motion", "Depth", "Camera", "GPU" })
                if (message != null && message.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return term;
            return "Other";
        }

        [Serializable] internal sealed class CameraData
        {
            public Vector3 position;
            public Quaternion rotation;
            public Matrix4x4 projection;
            public Rect viewport;
            public float aspect;
            public string clearFlags;
            public bool allowHdr, allowMsaa;
            public float fov, near, far, orthoSize, shadowDistance, renderScale;
            public int cullingMask, msaa, rendererIndex, cascades;
            public bool orthographic, depthTexture, opaqueTexture, postProcessing, renderShadows, mainShadows, additionalShadows;
            public string depthMode, antialiasing, renderer, logicalNear, logicalFar, logicalPosition;
            public string[] features;
            public List<ScalarSetting> featureSettings;
        }

        internal static EnvironmentData Environment(IssueComparison pair)
        {
            string Version(string name) => PackageInfo.FindForPackageName(name)?.version ?? "unavailable";
            return new EnvironmentData {
                unity = Application.unityVersion, urp = Version("com.unity.render-pipelines.universal"),
                coreRp = Version("com.unity.render-pipelines.core"),
                omni = OmniProductPaths.IsPackage ? Version(OmniProductPaths.PackageName) : "development checkout",
                omniBuild = typeof(RadialCamera).Module.ModuleVersionId.ToString(),
                converterBuild = typeof(OmniManagerWindow).Module.ModuleVersionId.ToString(),
                conversionRules = OmniConversionRuleRegistry.All.Select(r => r.Id + " " + r.OutputFormat).ToArray(),
                os = SystemInfo.operatingSystemFamily + " " + System.Environment.OSVersion.Version,
                gpu = SystemInfo.graphicsDeviceName, api = SystemInfo.graphicsDeviceType.ToString(),
                colorSpace = QualitySettings.activeColorSpace.ToString(), qualityIndex = QualitySettings.GetQualityLevel(),
                method = pair?.Method ?? "SetupDiagnostic", frame = Time.frameCount, comparisonGeneration = pair?.Generation ?? 0,
                width = pair?.Width ?? 0, height = pair?.Height ?? 0, standardMayClip = pair?.StandardMayClip ?? false,
                standard = pair == null ? null : ReadCamera(pair.StandardCamera ?? pair.OmniCamera),
                logarithmic = pair == null ? null : ReadCamera(pair.OmniCamera)
            };
        }

        private static CameraData ReadCamera(Camera camera)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            var additional = camera.GetComponent<UniversalAdditionalCameraData>();
            int index = additional == null ? -1 : new SerializedObject(additional).FindProperty("m_RendererIndex")?.intValue ?? -1;
            ScriptableRendererData renderer = null;
            if (pipeline != null)
                OmniForwardRenderingPathValidator.TryResolveRendererData(pipeline, index, out renderer, out _);
            var radial = camera.GetComponent<RadialCamera>();
            var options = new List<ScalarSetting>();
            if (renderer != null)
                foreach (var feature in renderer.rendererFeatures)
                {
                    if (feature == null || feature.GetType().Assembly != typeof(UniversalRendererData).Assembly) continue;
                    using var serialized = new SerializedObject(feature);
                    foreach (string path in new[] { "settings.Event", "m_Settings.technique", "m_Settings.decalLayers",
                        "m_Settings.maxDrawDistance", "m_Settings.dBufferSettings.surfaceData" })
                    {
                        var field = serialized.FindProperty(path);
                        if (field == null) continue;
                        float value;
                        switch (field.propertyType)
                        {
                            case SerializedPropertyType.Boolean: value = field.boolValue ? 1 : 0; break;
                            case SerializedPropertyType.Float: value = field.floatValue; break;
                            case SerializedPropertyType.Enum:
                            case SerializedPropertyType.Integer: value = field.intValue; break;
                            default: continue;
                        }
                        options.Add(new ScalarSetting { property = feature.GetType().Name + "." + path, value = value });
                    }
                }
            ReadSsaoVolume(camera, additional, options);
            return new CameraData {
                position = camera.transform.position, rotation = camera.transform.rotation, projection = camera.projectionMatrix,
                viewport = camera.rect, aspect = camera.aspect, clearFlags = camera.clearFlags.ToString(),
                allowHdr = camera.allowHDR, allowMsaa = camera.allowMSAA,
                fov = camera.fieldOfView, near = camera.nearClipPlane, far = camera.farClipPlane, orthographic = camera.orthographic,
                orthoSize = camera.orthographicSize, cullingMask = camera.cullingMask, depthMode = camera.depthTextureMode.ToString(),
                logicalNear = radial?.EffectiveNearClip.ToString(), logicalFar = radial?.EffectiveFarClip.ToString(),
                logicalPosition = Omni.Logical.RenderPose.TryResolve(camera.transform, out var pose) ? pose.Position.ToString() : "unavailable",
                featureSettings = options,
                depthTexture = additional?.requiresDepthTexture ?? pipeline?.supportsCameraDepthTexture ?? false,
                opaqueTexture = additional?.requiresColorTexture ?? pipeline?.supportsCameraOpaqueTexture ?? false,
                postProcessing = additional?.renderPostProcessing ?? false, renderShadows = additional?.renderShadows ?? true,
                mainShadows = pipeline?.supportsMainLightShadows ?? false, additionalShadows = pipeline?.supportsAdditionalLightShadows ?? false,
                antialiasing = additional?.antialiasing.ToString() ?? "None", msaa = pipeline?.msaaSampleCount ?? 1,
                shadowDistance = pipeline?.shadowDistance ?? 0, cascades = pipeline?.shadowCascadeCount ?? 0,
                renderScale = pipeline?.renderScale ?? 1, rendererIndex = index,
                renderer = renderer == null ? "unavailable" : SafeType(renderer.GetType()),
                features = renderer == null ? Array.Empty<string>() : renderer.rendererFeatures.Select(
                    feature => feature == null ? "missing" : SafeType(feature.GetType()) + (feature.isActive ? " on" : " off")).ToArray()
            };
        }

        // SSAO の値は、Renderer Feature ではなく Volume で決まります。このCameraに効く値を調べます。
        private static void ReadSsaoVolume(Camera camera, UniversalAdditionalCameraData additional, List<ScalarSetting> options)
        {
            VolumeManager manager = VolumeManager.instance;
            if (!manager.isInitialized) return;
            Transform trigger = additional != null && additional.volumeTrigger != null ? additional.volumeTrigger : camera.transform;
            VolumeStack stack = manager.CreateStack();
            try
            {
                manager.Update(stack, trigger, additional != null ? additional.volumeLayerMask : (LayerMask)1);
                var ssao = stack.GetComponent<ScreenSpaceAmbientOcclusionVolumeOverride>();
                if (ssao == null) return;
                void Add(string property, float value) =>
                    options.Add(new ScalarSetting { property = nameof(ScreenSpaceAmbientOcclusion) + ".volume." + property, value = value });
                Add("mode", (int)ssao.mode);
                Add("quality", (int)ssao.quality);
                Add("afterOpaque", ssao.afterOpaque ? 1 : 0);
                Add("depthSource", (int)ssao.depthSource);
                Add("intensity", ssao.intensity);
                Add("radius", ssao.radius);
                Add("minimumRadiusInPixels", ssao.minimumRadiusInPixels);
            }
            finally { manager.DestroyStack(stack); }
        }

        private static string SafeType(Type type) =>
            type.Assembly == typeof(UniversalRendererData).Assembly || type.Assembly == typeof(RadialCamera).Assembly
                ? type.Name : "Custom";

        [Serializable] internal sealed class Details
        {
            public string scope = "selected renderers and descendants";
            public List<RendererData> renderers = new();
            public List<MaterialData> materials = new();
        }
        [Serializable] internal sealed class RendererData
        {
            public string id, kind, motion, shadows;
            public bool enabled, active;
            public int[] materials;
        }
        [Serializable] internal sealed class MaterialData
        {
            public int id, queue, sourceShader, currentShader, convertedShader, passCount, compilerWarnings, compilerErrors;
            public bool switchedInPlace, instancing;
            public int[] enabledPasses, keywordIds, dependencies;
            public string conversionVerdict = "unavailable";
            public string[] conversionReasons;
            public List<ScalarSetting> scalarSettings;
        }

        [Serializable] internal sealed class ScalarSetting
        {
            public string property;
            public float value;
        }

        internal static Details Inspect(Renderer[] candidates, out string privateIndex, bool extended = false)
        {
            var result = new Details();
            var ids = new Dictionary<string, int>(StringComparer.Ordinal);
            var materials = new Dictionary<Material, int>();
            var local = new List<string>();
            int Id(string identity)
            {
                if (string.IsNullOrEmpty(identity)) return 0;
                if (!ids.TryGetValue(identity, out int id)) ids.Add(identity, id = ids.Count + 1);
                return id;
            }
            int ShaderId(Shader shader) => shader == null ? 0 : Id("shader/" + GlobalObjectId.GetGlobalObjectIdSlow(shader));
            int MaterialId(Material mat)
            {
                if (mat == null) return 0;
                if (materials.TryGetValue(mat, out int prior)) return prior;
                int id = materials.Count + 1;
                materials.Add(mat, id);
                var shader = mat.shader;
                bool mapped = OmniMaterialShaderSwitchService.TryGetAppliedShaderMapping(mat, out var source, out var converted);
                var path = AssetDatabase.GetAssetPath(shader);
                if (!mapped && !string.IsNullOrEmpty(path))
                {
                    if (OmniGeneratedShaderGuid.TryFindSource(shader, out source)) converted = shader;
                    else
                    {
                        converted = AssetDatabase.LoadAssetAtPath<Shader>(RadialMaterialConverter.GetOmniOutputPath(path));
                        if (converted != null) source = shader;
                    }
                }
                OmniConversionVerdict verdict = null;
                if (OmniConversionRuleRegistry.TryClassify(AssetDatabase.GetAssetPath(source != null ? source : shader), out var item))
                    OmniConversionGuarantee.TryGetVerdict(item.Item, out verdict);
                var messages = shader == null ? Array.Empty<UnityEditor.ShaderMessage>() : ShaderUtil.GetShaderMessages(shader);
                var dependencies = string.IsNullOrEmpty(path) ? Array.Empty<string>() : AssetDatabase.GetDependencies(path, true);
                var record = new MaterialData { id = id, queue = mat.renderQueue, instancing = mat.enableInstancing,
                    currentShader = ShaderId(shader), sourceShader = ShaderId(source), convertedShader = ShaderId(converted),
                    switchedInPlace = mapped, passCount = mat.passCount,
                    conversionVerdict = verdict?.kind.ToString() ?? "unavailable",
                    conversionReasons = verdict?.reasons?.Select(reason => reason.ToString()).ToArray(),
                    enabledPasses = Enumerable.Range(0, mat.passCount).Where(i => mat.GetShaderPassEnabled(mat.GetPassName(i))).ToArray(),
                    keywordIds = mat.shaderKeywords.Select(k => Id("keyword/" + k)).ToArray(),
                    dependencies = dependencies.Select(p => Id("asset/" + AssetDatabase.AssetPathToGUID(p))).ToArray(),
                    compilerWarnings = messages.Count(m => m.severity.ToString() == "Warning"),
                    compilerErrors = messages.Count(m => m.severity.ToString() == "Error") };
                if (extended)
                {
                    record.scalarSettings = new List<ScalarSetting>();
                    foreach (string property in new[] { "_Surface", "_Blend", "_Cull", "_ZWrite", "_Cutoff", "_Metallic", "_Smoothness" })
                        if (mat.HasFloat(property))
                            record.scalarSettings.Add(new ScalarSetting { property = property, value = mat.GetFloat(property) });
                }
                result.materials.Add(record);
                local.Add("material-" + id + " " + GlobalObjectId.GetGlobalObjectIdSlow(mat));
                return id;
            }
            foreach (var renderer in candidates.Distinct())
            {
                string id = "renderer-" + (result.renderers.Count + 1);
                local.Add(id + " " + GlobalObjectId.GetGlobalObjectIdSlow(renderer));
                result.renderers.Add(new RendererData { id = id, kind = renderer.GetType().Name,
                    enabled = renderer.enabled, active = renderer.gameObject.activeInHierarchy,
                    motion = renderer.motionVectorGenerationMode.ToString(), shadows = renderer.shadowCastingMode.ToString(),
                    materials = renderer.sharedMaterials.Select(MaterialId).ToArray() });
            }
            local.AddRange(ids.Select(k => k.Value + " " + k.Key));
            privateIndex = string.Join("\n", local);
            return result;
        }
    }
}
