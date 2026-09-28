using System;
using System.IO;
using System.Linq;
using Omni.Logical;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Quaternion = UnityEngine.Quaternion;
using Transform = UnityEngine.Transform;

namespace Omni.Verification.Editor
{
    public static partial class LightingVerificationSceneBuilder
    {
        public const string TerminalBallIsolationScenePath =
            "Assets/Omni/Verification/Functions/Lighting/TerminalBallIsolation.unity";

        /// <summary>
        /// Terminalの球mesh/Materialと焼成反射Cubemapだけを原点へ移し、
        /// 再度開ける最小Sceneを作る。TerminalSceneとベイク資産は変更しない。
        /// </summary>
        [MenuItem("Window/Omni Development/Verification/Build Terminal Ball Isolation Scene")]
        public static string BuildTerminalBallIsolationScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Exit Play Mode and wait for compilation.");
            if (File.Exists(TerminalBallIsolationScenePath))
                return "Terminal ball isolation Scene already exists: " + TerminalBallIsolationScenePath;
            Scene terminal = SceneManager.GetSceneByPath(TerminalScenePath);
            if (!terminal.IsValid() || !terminal.isLoaded || terminal.isDirty)
                throw new InvalidOperationException("A clean loaded TerminalScene is required.");
            Transform ball = terminal.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Single(item => item.name == "UnityMaterialBall");
            Camera sourceCamera = terminal.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == "MainCamera" && item.GetComponent<Omni.RadialCamera>() != null);
            ReflectionProbe sourceProbe = terminal.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ReflectionProbe>(true))
                .Single(item => item.name == "Reflection Probe Main");
            Texture cubemap = sourceProbe.bakedTexture;
            if (sourceProbe.mode != ReflectionProbeMode.Baked ||
                cubemap == null || cubemap.dimension != TextureDimension.Cube ||
                string.IsNullOrEmpty(AssetDatabase.GetAssetPath(cubemap)))
                throw new InvalidOperationException("Main Reflection Probe has no persistent baked Cubemap.");

            MeshFilter sourceSphere = ball.Find("Ball/Ball_Part")?.GetComponent<MeshFilter>();
            if (sourceSphere == null || sourceSphere.sharedMesh == null ||
                !RenderPose.TryResolve(sourceSphere.transform, out RenderPose spherePose) ||
                !spherePose.TryGetWorldAabb(sourceSphere.sharedMesh.bounds, out Aabb physicalBounds))
                throw new InvalidOperationException("Cannot resolve physical Terminal sphere bounds.");
            Position3 physicalCenter = physicalBounds.Center;
            Scene previousActive = SceneManager.GetActiveScene();
            int previousSceneCount = SceneManager.sceneCount;
            Scene fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            bool saved = false;
            try
            {
                if (!SceneManager.SetActiveScene(fixture))
                    throw new InvalidOperationException("Could not activate owned ball fixture Scene.");
                var root = new GameObject("Terminal Ball Isolation");
                SceneManager.MoveGameObjectToScene(root, fixture);
                int partCount = 0;
                foreach (string groupName in new[] { "Ball", "Stand" })
                {
                    Transform sourceGroup = ball.Find(groupName);
                    if (sourceGroup == null) throw new InvalidOperationException("Missing ball group: " + groupName);
                    var group = new GameObject(groupName);
                    group.transform.SetParent(root.transform, false);
                    foreach (MeshRenderer sourceRenderer in sourceGroup.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        Mesh mesh = sourceRenderer.GetComponent<MeshFilter>()?.sharedMesh;
                        if (mesh == null || sourceRenderer.sharedMaterials.Length == 0 ||
                            !RenderPose.TryResolve(sourceRenderer.transform, out RenderPose pose) ||
                            !pose.TryGetRelative(physicalCenter, out Omni.Logical.Vector3 relative) ||
                            !relative.TryToFloat3(out Unity.Mathematics.float3 position))
                            throw new InvalidOperationException("Cannot resolve ball part: " + sourceRenderer.name);
                        var part = new GameObject(sourceRenderer.name);
                        part.transform.SetParent(group.transform, false);
                        part.transform.SetPositionAndRotation(
                            new UnityEngine.Vector3(position.x, position.y, position.z),
                            sourceRenderer.transform.rotation);
                        part.transform.localScale = sourceRenderer.transform.lossyScale;
                        part.AddComponent<MeshFilter>().sharedMesh = mesh;
                        MeshRenderer renderer = part.AddComponent<MeshRenderer>();
                        renderer.sharedMaterials = sourceRenderer.sharedMaterials;
                        renderer.shadowCastingMode = sourceRenderer.shadowCastingMode;
                        renderer.receiveShadows = sourceRenderer.receiveShadows;
                        renderer.reflectionProbeUsage = sourceRenderer.reflectionProbeUsage;
                        renderer.lightProbeUsage = LightProbeUsage.Off;
                        partCount++;
                    }
                }
                if (partCount < 8) throw new InvalidOperationException("The minimal Scene lost ball or stand parts.");

                Renderer sourceFloor = terminal.GetRootGameObjects()
                    .SelectMany(sceneRoot => sceneRoot.GetComponentsInChildren<Renderer>(true))
                    .Single(item => HierarchyPath(item.transform) ==
                        "Root/MainRoom/Terminal_MainRoom/Floor Center Ring");
                GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.name = "Contact Floor";
                floor.transform.SetParent(root.transform, false);
                floor.transform.localPosition = new UnityEngine.Vector3(0f, -0.9f, 0f);
                floor.transform.localScale = new UnityEngine.Vector3(4f, 0.2f, 4f);
                floor.GetComponent<Renderer>().sharedMaterial = sourceFloor.sharedMaterial;
                floor.GetComponent<Renderer>().lightProbeUsage = LightProbeUsage.Off;

                var probeOwner = new GameObject("Reflection Probe Main - Source Cubemap");
                probeOwner.transform.SetParent(root.transform, false);
                ReflectionProbe probe = probeOwner.AddComponent<ReflectionProbe>();
                probe.mode = ReflectionProbeMode.Custom;
                probe.customBakedTexture = cubemap;
                probe.size = new UnityEngine.Vector3(8f, 8f, 8f);
                probe.boxProjection = sourceProbe.boxProjection;
                probe.intensity = sourceProbe.intensity;

                var sunOwner = new GameObject("Controlled Directional Light");
                sunOwner.transform.SetParent(root.transform, false);
                Light sun = sunOwner.AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.intensity = 1f;
                sun.color = Color.white;
                sun.shadows = LightShadows.Soft;
                sunOwner.transform.rotation = RenderSettings.sun != null
                    ? RenderSettings.sun.transform.rotation
                    : Quaternion.Euler(50f, -30f, 0f);
                RenderSettings.sun = sun;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.2f, 0.2f, 0.2f);
                RenderSettings.reflectionIntensity = 1f;

                var cameraOwner = new GameObject("Ball Isolation Camera");
                cameraOwner.tag = "MainCamera";
                cameraOwner.transform.SetParent(root.transform, false);
                Camera camera = cameraOwner.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.12f, 0.13f, 0.15f);
                camera.allowHDR = true;
                camera.fieldOfView = 40f;
                camera.nearClipPlane = 0.03f;
                camera.farClipPlane = 30f;
                camera.aspect = 16f / 9f;
                cameraOwner.transform.position = new UnityEngine.Vector3(1.2f, 0.5f, -3.5f);
                cameraOwner.transform.rotation = Quaternion.LookRotation(
                    new UnityEngine.Vector3(0f, -0.3f, 0f) - cameraOwner.transform.position,
                    UnityEngine.Vector3.up);
                UniversalAdditionalCameraData additional =
                    cameraOwner.AddComponent<UniversalAdditionalCameraData>();
                additional.SetRenderer(ResolveTerminalSsaoRendererIndex(sourceCamera,
                    (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline));
                additional.renderPostProcessing = false;
                additional.antialiasing = AntialiasingMode.None;
                Omni.RadialCamera radial = cameraOwner.AddComponent<Omni.RadialCamera>();
                radial.mode = Omni.RadialMode.SmoothLinearLog;
                radial.autoRadialScale = false;
                radial.octaveStep = 0.01f;
                radial.SetIdentityViewScale();

                Directory.CreateDirectory(Path.GetDirectoryName(TerminalBallIsolationScenePath));
                if (!EditorSceneManager.SaveScene(fixture, TerminalBallIsolationScenePath))
                    throw new InvalidOperationException("Could not save ball isolation Scene.");
                saved = true;
                return "Saved minimal Terminal ball Scene: " + TerminalBallIsolationScenePath +
                    "; parts=" + partCount + "; sourceCubemap=" + AssetDatabase.GetAssetPath(cubemap);
            }
            finally
            {
                if (fixture.IsValid() && fixture.isLoaded)
                    EditorSceneManager.CloseScene(fixture, true);
                if (previousActive.IsValid() && previousActive.isLoaded &&
                    SceneManager.GetActiveScene() != previousActive)
                    SceneManager.SetActiveScene(previousActive);
                if (terminal.isDirty || SceneManager.sceneCount != previousSceneCount)
                    throw new InvalidOperationException("Ball Scene generation changed source Scene state.");
                if (!saved && File.Exists(TerminalBallIsolationScenePath))
                    Debug.LogWarning("Incomplete ball isolation Scene needs inspection: " +
                        TerminalBallIsolationScenePath);
            }
        }
    }
}
