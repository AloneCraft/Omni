using Omni.Editor.Viewport;
using Omni.Editor.State;
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Diagnostics
{
    /// <summary>現在の比較Sceneを保存せず、指定した列だけのGPU出力を取得します。</summary>
    [InitializeOnLoad]
    public static class OmniSceneNoiseProbe
    {
        private static readonly List<RadialRendererTransientSuppressionLease> Hidden = new();
        private static bool running;
        private static bool previousAsyncCompilation;
        private static readonly List<(Light Light, LightShadows Shadows)> Lights = new();
        private static UniversalRenderer primingRenderer;
        private static DepthPrimingMode previousPriming;
        private static readonly List<(ScriptableRendererFeature Feature, bool Active)> Features = new();
        private static readonly List<(RadialCamera Driver, float LinearRadius)> RadialDrivers = new();
        private static OmniViewState viewState;
        private static Camera previousWarpCamera;
        private static bool previousExploreFromSceneView;
        private static Type frameUtility;
        private static Action frameTick;
        private static Camera packetCamera;
        private static Renderer packetRenderer;
        private static readonly List<Camera> DisabledCameras = new();
        private static SceneView gizmoView;
        private static bool previousGizmos;
        private static string diagnosticMode;
        internal static bool ForceClearColor => running && diagnosticMode == "clear";
        static OmniSceneNoiseProbe()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Restore;
            EditorApplication.quitting += Restore;
        }
        public static void Begin(string filter, Action<bool, string> completed)
        {
            if (filter == "reimport")
            {
                AssetDatabase.ImportAsset("Assets/Omni/Runtime/Sharders/RadialInject.hlsl", ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset("Assets/Omni/Radial/Universal Render Pipeline/Shaders/Lit.shader", ImportAssetOptions.ForceUpdate);
                completed(true, "Radial Lit reimported.");
                return;
            }
            if (filter == "frame-api")
            {
                var text = new StringBuilder();
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                    foreach (string name in new[] { "UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerUtility", "UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerEvent", "UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerEventData" })
                    {
                        var type = assembly.GetType(name);
                        if (type == null) continue;
                        text.AppendLine(type.FullName);
                        foreach (var member in type.GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance))
                            text.AppendLine(member.ToString());
                    }
                Directory.CreateDirectory("Logs/SceneNoise");
                File.WriteAllText("Logs/SceneNoise/frame-api.txt", text.ToString());
                completed(true, "Frame debugger API inventory saved.");
                return;
            }
            if (running) throw new InvalidOperationException("Noise probe is busy.");
            previousAsyncCompilation = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            running = true;
            try
            {
                var scene = SceneManager.GetActiveScene();
                var roots = scene.GetRootGameObjects();
                var report = new StringBuilder();
                report.AppendLine("Scene=" + scene.path + ", dirty=" + scene.isDirty);
                var parts = filter.Split('~');
                var choices = parts[0].Split(',');
                string subset = parts.Length > 1 ? parts[1] : "all";
                diagnosticMode = parts.Length > 2 ? parts[2] : null;
                bool describeRenderers = parts.Any(
                    value => string.Equals(value, "details", StringComparison.Ordinal));
                string hideOption = parts.Skip(2).FirstOrDefault(
                    value => value.StartsWith("hide=", StringComparison.Ordinal));
                HashSet<string> rendererNamesToHide = hideOption == null
                    ? null
                    : hideOption.Substring("hide=".Length)
                        .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                        .ToHashSet(StringComparer.Ordinal);
                if (rendererNamesToHide != null && rendererNamesToHide.Count == 0)
                    throw new InvalidOperationException("hide= requires at least one renderer name.");
                int explicitlyHiddenRendererCount = 0;
                string cameraOption = parts.Skip(2).FirstOrDefault(
                    value => value.StartsWith("camera=", StringComparison.Ordinal));
                Camera camera = SceneView.lastActiveSceneView.camera;
                if (cameraOption != null)
                {
                    string cameraName = cameraOption.Substring("camera=".Length);
                    camera = Resources.FindObjectsOfTypeAll<Camera>().SingleOrDefault(
                        candidate => candidate != null && !EditorUtility.IsPersistent(candidate) &&
                            candidate.gameObject.scene.IsValid() && candidate.name == cameraName);
                    if (camera == null)
                        throw new InvalidOperationException("Scene Camera was not found: " + cameraName);
                }
                report.AppendLine($"Camera={camera.transform.position:R}, near={camera.nearClipPlane:R}, far={camera.farClipPlane:R}");
                report.AppendLine($"Ortho={camera.orthographic}, rotation={camera.transform.rotation}, projection={camera.projectionMatrix}");
                string driverOption = parts.Skip(2).FirstOrDefault(
                    value => value.StartsWith("driver=", StringComparison.Ordinal));
                if (driverOption != null)
                {
                    string driverName = driverOption.Substring("driver=".Length);
                    Camera driverCamera = Resources.FindObjectsOfTypeAll<Camera>().SingleOrDefault(
                        candidate => candidate != null && !EditorUtility.IsPersistent(candidate) &&
                            candidate.gameObject.scene.IsValid() && candidate.name == driverName &&
                            candidate.GetComponent<RadialCamera>() != null);
                    if (driverCamera == null)
                        throw new InvalidOperationException(
                            "Scene RadialCamera was not found: " + driverName);

                    viewState = OmniViewStateRegistry.GetOrCreate(SceneView.lastActiveSceneView);
                    previousWarpCamera = viewState.WarpCameraOverride;
                    previousExploreFromSceneView = viewState.ExploreFromSceneView;
                    viewState.WarpCameraOverride = driverCamera;
                    viewState.ExploreFromSceneView = true;
                    report.AppendLine("Temporary Scene View radial driver: " + driverCamera.name);
                }
                string radiusOption = parts.Skip(2).FirstOrDefault(
                    value => value.StartsWith("radius=", StringComparison.Ordinal));
                if (radiusOption != null)
                {
                    string value = radiusOption.Substring("radius=".Length);
                    if (!float.TryParse(value, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float radius) ||
                        !float.IsFinite(radius) || radius <= 0f)
                    {
                        throw new InvalidOperationException("Invalid radial radius: " + value);
                    }

                    foreach (var driver in Resources.FindObjectsOfTypeAll<RadialCamera>())
                    {
                        if (driver == null || EditorUtility.IsPersistent(driver) ||
                            !driver.gameObject.scene.IsValid())
                        {
                            continue;
                        }

                        RadialDrivers.Add((driver, driver.linearRadius));
                        report.AppendLine(
                            $"Temporary radial radius: {driver.name}, " +
                            $"from={driver.linearRadius:R}, to={radius:R}");
                        driver.linearRadius = radius;
                    }

                    if (RadialDrivers.Count == 0)
                        throw new InvalidOperationException("No scene RadialCamera was found.");
                }
                if (diagnosticMode == "nogame")
                    foreach (var other in UnityEngine.Resources.FindObjectsOfTypeAll<Camera>())
                        if (!EditorUtility.IsPersistent(other) && other.cameraType == CameraType.Game && other.enabled && other.gameObject.activeInHierarchy)
                        { DisabledCameras.Add(other); other.enabled = false; }
                if (diagnosticMode == "nogizmos")
                {
                    gizmoView = SceneView.lastActiveSceneView; previousGizmos = gizmoView.drawGizmos;
                    gizmoView.drawGizmos = false;
                }
                if (diagnosticMode == "noao" || diagnosticMode == "nodecals")
                {
                    var asset = (GraphicsSettings.currentRenderPipeline ??
                        QualitySettings.renderPipeline ??
                        GraphicsSettings.defaultRenderPipeline) as
                        UniversalRenderPipelineAsset;
                    if (asset == null)
                        throw new InvalidOperationException("Universal render pipeline asset unavailable.");
                    var serialized = new SerializedObject(asset);
                    int index = serialized.FindProperty("m_DefaultRendererIndex").intValue;
                    UniversalAdditionalCameraData additionalCameraData =
                        camera.GetComponent<UniversalAdditionalCameraData>();
                    if (additionalCameraData != null)
                    {
                        var serializedCameraData = new SerializedObject(additionalCameraData);
                        SerializedProperty rendererIndex =
                            serializedCameraData.FindProperty("m_RendererIndex");
                        if (rendererIndex != null && rendererIndex.intValue >= 0)
                            index = rendererIndex.intValue;
                    }

                    SerializedProperty rendererDataList =
                        serialized.FindProperty("m_RendererDataList");
                    if (index < 0 || index >= rendererDataList.arraySize)
                        throw new InvalidOperationException(
                            $"Camera renderer index is out of range: {index}.");
                    var data = (ScriptableRendererData)rendererDataList
                        .GetArrayElementAtIndex(index).objectReferenceValue;
                    if (data == null)
                        throw new InvalidOperationException(
                            $"Camera renderer data is unavailable: index={index}.");
                    report.AppendLine(
                        $"Camera renderer data={data.name}, index={index}");
                    string featureType = diagnosticMode == "noao"
                        ? "ScreenSpaceAmbientOcclusion"
                        : "DecalRendererFeature";
                    foreach (var feature in data.rendererFeatures)
                        if (feature != null && feature.GetType().Name == featureType)
                        {
                            Features.Add((feature, feature.isActive));
                            report.AppendLine(
                                $"Disabled renderer feature={feature.name}, type={featureType}, " +
                                $"wasActive={feature.isActive}");
                            feature.SetActive(false);
                        }
                    if (Features.Count == 0)
                        throw new InvalidOperationException(
                            $"Renderer feature was not found: {featureType}");
                }
                if (parts.Length > 2 && parts[2] == "nopriming")
                {
                    var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                    primingRenderer = asset?.scriptableRenderer as UniversalRenderer;
                    if (primingRenderer == null) throw new InvalidOperationException("Universal renderer unavailable.");
                    previousPriming = primingRenderer.depthPrimingMode;
                    report.AppendLine("Previous priming=" + previousPriming);
                    primingRenderer.depthPrimingMode = DepthPrimingMode.Disabled;
                }
                if (parts.Length > 2 && parts[2] == "noshadows")
                    foreach (var light in UnityEngine.Object.FindObjectsByType<Light>(
                                 FindObjectsInactive.Exclude))
                    {
                        Lights.Add((light, light.shadows));
                        light.shadows = LightShadows.None;
                    }
                foreach (var root in roots)
                {
                    var renderers = root.GetComponentsInChildren<Renderer>(true);
                    report.AppendLine($"Root={root.name}, position={root.transform.position:R}, renderers={renderers.Length}");
                    bool keep = parts[0] == "all" || choices.Any(c => root.name.StartsWith(c + "_", StringComparison.Ordinal));
                    foreach (var renderer in renderers)
                    {
                        var logical = renderer.GetComponentInParent<Omni.Logical.Transform>();
                        if (describeRenderers || root.name.StartsWith("2_", StringComparison.Ordinal))
                        {
                            MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
                            SkinnedMeshRenderer skinned = renderer as SkinnedMeshRenderer;
                            string meshName = meshFilter != null
                                ? meshFilter.sharedMesh?.name
                                : skinned != null ? skinned.sharedMesh?.name : null;
                            Material material = renderer.sharedMaterial;
                            report.AppendLine($"  {renderer.name}, parent={renderer.transform.parent?.name}, logical={logical?.name}, logicalSibling={(logical != null ? logical.transform.GetSiblingIndex() : -1)}, position={renderer.transform.position:R}, scale={renderer.transform.lossyScale:R}, material={material?.name}, materialPath={AssetDatabase.GetAssetPath(material)}, shader={material?.shader.name}, shaderPath={AssetDatabase.GetAssetPath(material?.shader)}, shaderSupported={material?.shader != null && material.shader.isSupported}, passCount={material?.passCount ?? -1}, keywords={string.Join("|", material?.shaderKeywords ?? Array.Empty<string>())}, mesh={meshName}");
                        }
                        if (renderer.name == "Cube")
                        {
                            var block = new MaterialPropertyBlock(); renderer.GetPropertyBlock(block);
                            report.AppendLine($"Cube logical={logical?.name}, shaderPath={AssetDatabase.GetAssetPath(renderer.sharedMaterial?.shader)}, use={block.GetFloat("_RadialGlobal_UseRadialTransform")}");
                        }
                        bool neutral = logical != null && logical.IsPoseNeutralizedForFiniteProxy;
                        bool keepRenderer = keep && (subset == "all" ||
                            (subset == "safe" && !neutral) || (subset == "neutral" && neutral) ||
                            (subset == "mesh" && renderer.GetComponent("TextMeshPro") == null) ||
                            (subset == "text" && renderer.GetComponent("TextMeshPro") != null) ||
                            (subset == "cube" && renderer.name == "Cube") ||
                            (int.TryParse(subset, out int index) && logical != null && logical.transform.GetSiblingIndex() == index));
                        bool explicitlyHidden = rendererNamesToHide != null &&
                            rendererNamesToHide.Contains(renderer.name);
                        if (explicitlyHidden)
                        {
                            explicitlyHiddenRendererCount++;
                            report.AppendLine($"  Temporarily hidden renderer={renderer.name}");
                        }
                        if (!keepRenderer || explicitlyHidden)
                        {
                            Hidden.Add(RadialRendererSuppressionRegistry.AcquireTransient(
                                renderer, RadialTransientSuppressionOwner.Diagnostics));
                        }
                    }
                }
                if (rendererNamesToHide != null && explicitlyHiddenRendererCount == 0)
                    throw new InvalidOperationException(
                        "No renderer matched hide=: " + string.Join(",", rendererNamesToHide));
                Directory.CreateDirectory("Logs/SceneNoise");
                File.WriteAllText("Logs/SceneNoise/inventory.txt", report.ToString());
                if (parts.Length > 2 && parts[2] == "frame")
                {
                    frameUtility = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerUtility")).First(t => t != null);
                    frameUtility.GetMethod("SetEnabled").Invoke(null, new object[] { true, UnityEditorInternal.ProfilerDriver.connectedProfiler });
                    int ticks = 0;
                    frameTick = () =>
                    {
                        try
                        {
                            SceneView.RepaintAll();
                            if (++ticks < 8) return;
                            var events = (Array)frameUtility.GetMethod("GetFrameEvents").Invoke(null, null);
                            var text = new StringBuilder("Events=" + events.Length + "\n");
                            var dataType = frameUtility.Assembly.GetType("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerEventData");
                            for (int i = 0; i < events.Length; i++)
                            {
                                text.AppendLine($"{i}: {frameUtility.GetMethod("GetFrameEventInfoName").Invoke(null, new object[] { i })} | {frameUtility.GetMethod("GetFrameEventObject").Invoke(null, new object[] { i })}");
                                var data = Activator.CreateInstance(dataType);
                                bool valid = (bool)frameUtility.GetMethod("GetFrameEventData").Invoke(null, new object[] { i, data });
                                if (valid) text.AppendLine(JsonUtility.ToJson(data));
                            }
                            File.WriteAllText("Logs/SceneNoise/frame-events.txt", text.ToString());
                            Restore(); completed(true, "Frame events saved: " + events.Length);
                        }
                        catch (Exception error) { Restore(); completed(false, error.ToString()); }
                    };
                    EditorApplication.update += OnFrameTick;
                    SceneView.lastActiveSceneView.Focus();
                    return;
                }
                string path = Path.GetFullPath("Logs/SceneNoise/columns-" + filter.Replace(',', '-') + ".png");
                if (cameraOption != null)
                {
                    CaptureCamera(camera, path);
                    Restore();
                    completed(true, "Camera GPU capture saved: " + path);
                    return;
                }
                packetCamera = camera;
                packetRenderer = roots.FirstOrDefault(r => r.name.StartsWith("2_", StringComparison.Ordinal))?.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name == "Cube");
                RenderPipelineManager.beginCameraRendering += CapturePacket;
                OmniSceneViewCapture.Begin(path, (ok, message) =>
                {
                    Restore();
                    completed(ok, message);
                });
            }
            catch
            {
                Restore();
                throw;
            }
        }
        private static void CaptureCamera(Camera camera, string path)
        {
            const int width = 1280;
            const int height = 720;
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                target.Create();
                camera.targetTexture = target;
                RenderTexture.active = target;
                camera.Render();
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(image);
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
        private static void OnFrameTick() => frameTick?.Invoke();
        private static void CapturePacket(ScriptableRenderContext context, Camera camera)
        {
            if (camera != packetCamera || packetRenderer == null) return;
            if (diagnosticMode == "nogrid") Omni.Editor.Viewport.OmniGridDepthRenderer.Dispose(SceneView.lastActiveSceneView);
            var block = new MaterialPropertyBlock(); packetRenderer.GetPropertyBlock(block);
            var material = packetRenderer.sharedMaterial;
            var packet = new OmniSceneNoisePacket
            {
                Projection = camera.projectionMatrix, View = camera.worldToCameraMatrix,
                ObjectMatrix = packetRenderer.localToWorldMatrix,
                Keywords = material.shaderKeywords,
            };
            for (int i = 0; i < material.shader.GetPropertyCount(); i++)
            {
                string name = material.shader.GetPropertyName(i);
                if (!name.StartsWith("_RadialGlobal_", StringComparison.Ordinal)) continue;
                if (material.shader.GetPropertyType(i) == ShaderPropertyType.Vector)
                    packet.Vectors.Add(new OmniSceneNoisePacket.Vector { Name = name, Value = block.HasVector(name) ? block.GetVector(name) : material.GetVector(name) });
                else
                    packet.Floats.Add(new OmniSceneNoisePacket.Scalar { Name = name, Value = block.HasFloat(name) ? block.GetFloat(name) : material.GetFloat(name) });
            }
            Directory.CreateDirectory("Logs/SceneNoise");
            File.WriteAllText("Logs/SceneNoise/cube-packet.json", JsonUtility.ToJson(packet, true));
            var alive = Resources.FindObjectsOfTypeAll<Renderer>().Where(r => !EditorUtility.IsPersistent(r) && r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy).ToArray();
            File.WriteAllLines("Logs/SceneNoise/live-renderers.txt", new[] { "Alive=" + alive.Length }.Concat(alive.Select(r => $"scene={r.gameObject.scene.name} name={r.name} parent={r.transform.parent?.name} flags={r.gameObject.hideFlags} material={r.sharedMaterial?.name} shader={r.sharedMaterial?.shader.name} position={r.transform.position:R} bounds={r.bounds} staticBatch={r.isPartOfStaticBatch}")));
        }
        private static void Restore()
        {
            foreach (var camera in DisabledCameras) if (camera != null) camera.enabled = true;
            DisabledCameras.Clear();
            if (gizmoView != null) gizmoView.drawGizmos = previousGizmos;
            gizmoView = null; diagnosticMode = null;
            RenderPipelineManager.beginCameraRendering -= CapturePacket;
            packetCamera = null; packetRenderer = null;
            if (running) ShaderUtil.allowAsyncCompilation = previousAsyncCompilation;
            EditorApplication.update -= OnFrameTick;
            frameTick = null;
            if (frameUtility != null) frameUtility.GetMethod("SetEnabled").Invoke(null, new object[] { false, UnityEditorInternal.ProfilerDriver.connectedProfiler });
            frameUtility = null;
            foreach (var item in Hidden)
                RadialRendererSuppressionRegistry.ReleaseTransient(item);
            Hidden.Clear(); running = false;
            foreach (var pair in Lights)
                if (pair.Light != null) pair.Light.shadows = pair.Shadows;
            Lights.Clear();
            if (primingRenderer != null) primingRenderer.depthPrimingMode = previousPriming;
            primingRenderer = null;
            foreach (var pair in Features)
                if (pair.Feature != null) pair.Feature.SetActive(pair.Active);
            Features.Clear();
            foreach (var pair in RadialDrivers)
                if (pair.Driver != null) pair.Driver.linearRadius = pair.LinearRadius;
            RadialDrivers.Clear();
            if (viewState != null)
            {
                viewState.WarpCameraOverride = previousWarpCamera;
                viewState.ExploreFromSceneView = previousExploreFromSceneView;
            }
            viewState = null;
            previousWarpCamera = null;
            SceneView.RepaintAll();
        }
    }
    [Serializable] internal sealed class OmniSceneNoisePacket
    {
        [Serializable] public struct Scalar { public string Name; public float Value; }
        [Serializable] public struct Vector { public string Name; public Vector4 Value; }
        public Matrix4x4 Projection, View, ObjectMatrix;
        public string[] Keywords;
        public List<Scalar> Floats = new();
        public List<Vector> Vectors = new();
    }
}
#endif
