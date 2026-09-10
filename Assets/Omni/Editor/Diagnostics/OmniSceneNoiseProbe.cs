using Omni.Editor.Viewport;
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
                AssetDatabase.ImportAsset("Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader", ImportAssetOptions.ForceUpdate);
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
                var camera = SceneView.lastActiveSceneView.camera;
                report.AppendLine($"Camera={camera.transform.position:R}, near={camera.nearClipPlane:R}, far={camera.farClipPlane:R}");
                report.AppendLine($"Ortho={camera.orthographic}, rotation={camera.transform.rotation}, projection={camera.projectionMatrix}");
                var parts = filter.Split('~');
                var choices = parts[0].Split(',');
                string subset = parts.Length > 1 ? parts[1] : "all";
                diagnosticMode = parts.Length > 2 ? parts[2] : null;
                if (diagnosticMode == "nogame")
                    foreach (var other in UnityEngine.Resources.FindObjectsOfTypeAll<Camera>())
                        if (!EditorUtility.IsPersistent(other) && other.cameraType == CameraType.Game && other.enabled && other.gameObject.activeInHierarchy)
                        { DisabledCameras.Add(other); other.enabled = false; }
                if (diagnosticMode == "nogizmos")
                {
                    gizmoView = SceneView.lastActiveSceneView; previousGizmos = gizmoView.drawGizmos;
                    gizmoView.drawGizmos = false;
                }
                if (parts.Length > 2 && parts[2] == "noao")
                {
                    var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                    var serialized = new SerializedObject(asset);
                    int index = serialized.FindProperty("m_DefaultRendererIndex").intValue;
                    var data = (ScriptableRendererData)serialized.FindProperty("m_RendererDataList")
                        .GetArrayElementAtIndex(index).objectReferenceValue;
                    foreach (var feature in data.rendererFeatures)
                        if (feature != null && feature.GetType().Name == "ScreenSpaceAmbientOcclusion")
                        {
                            Features.Add((feature, feature.isActive));
                            feature.SetActive(false);
                        }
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
                        if (root.name.StartsWith("2_", StringComparison.Ordinal))
                            report.AppendLine($"  {renderer.name}, parent={renderer.transform.parent?.name}, position={renderer.transform.position:R}, scale={renderer.transform.lossyScale:R}, material={renderer.sharedMaterial?.name}, shader={renderer.sharedMaterial?.shader.name}, mesh={renderer.GetComponent<MeshFilter>()?.sharedMesh?.name}");
                        var logical = renderer.GetComponentInParent<Omni.Logical.Transform>();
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
                        if (!keepRenderer)
                        {
                            Hidden.Add(RadialRendererSuppressionRegistry.AcquireTransient(
                                renderer, RadialTransientSuppressionOwner.Diagnostics));
                        }
                    }
                }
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
