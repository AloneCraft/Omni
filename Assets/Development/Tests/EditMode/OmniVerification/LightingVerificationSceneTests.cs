using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 照明機能をTerminalから独立して再現できる検証シーンの存在を保証します。
    /// </summary>
    [TestFixture]
    public sealed class LightingVerificationSceneTests
    {
        [Test]
        public void LightingScenes_AreGeneratedAsStandaloneScenes()
        {
            string[] scenePaths =
            {
                "Assets/Omni/Verification/Functions/Lighting/ReflectionProbes.unity",
                "Assets/Omni/Verification/Functions/Lighting/RealtimeShadows.unity",
                "Assets/Omni/Verification/Functions/Lighting/AdaptiveProbeVolumes.unity",
                "Assets/Omni/Verification/Functions/Lighting/Lightmaps.unity"
            };

            foreach (string scenePath in scenePaths)
            {
                SceneAsset scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
                Assert.That(scene, Is.Not.Null, scenePath + " が生成されていません。");
            }
        }

        [Test]
        public void ReflectionScene_HasBakedAndRealtimeProbeComparisonRig()
        {
            const string path =
                "Assets/Omni/Verification/Functions/Lighting/ReflectionProbes.unity";
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                ReflectionProbe[] probes = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<ReflectionProbe>(true))
                    .ToArray();
                Assert.That(probes.Count(probe => probe.mode == ReflectionProbeMode.Baked),
                    Is.EqualTo(2), "Baked probe は重複領域を含む2個必要です。");
                Assert.That(probes.Count(probe => probe.mode == ReflectionProbeMode.Realtime),
                    Is.EqualTo(1), "ViaScripting realtime probe が1個必要です。");
                Assert.That(probes, Has.All.Matches<ReflectionProbe>(
                    probe => probe.hdr && probe.boxProjection),
                    "すべての Reflection Probe で HDR と Box Projection が必要です。");
                ReflectionProbe realtime = probes.Single(
                    probe => probe.mode == ReflectionProbeMode.Realtime);
                Assert.That(realtime.refreshMode,
                    Is.EqualTo(ReflectionProbeRefreshMode.ViaScripting));

                LightingVerificationController controller = scene.GetRootGameObjects()
                    .SelectMany(root =>
                        root.GetComponentsInChildren<LightingVerificationController>(true))
                    .Single();
                Assert.That(controller.Feature,
                    Is.EqualTo(LightingVerificationFeature.ReflectionProbes));
                Assert.That(controller.CaptureCamera, Is.Not.Null);
                Assert.That(controller.StandardCaptureCamera, Is.Not.Null);
                Assert.That(controller.StandardCaptureCamera,
                    Is.Not.SameAs(controller.CaptureCamera));
                Assert.That(
                    controller.StandardCaptureCamera.GetComponent<Omni.RadialCamera>(),
                    Is.Null);
                Assert.That(controller.StandardWitness, Is.Not.Null);
                Assert.That(controller.OmniWitness, Is.Not.Null);
                Assert.That(controller.BakedProbe, Is.Not.Null);
                Assert.That(controller.RealtimeProbe, Is.Not.Null);
                Assert.That(controller.OverlapProbe, Is.Not.Null);
                Assert.That(controller.LightingSpace, Is.Not.Null);
                Assert.That(controller.StandardWitness.transform.position,
                    Is.EqualTo(controller.OmniWitness.transform.position));
                Assert.That(controller.StandardWitness,
                    Is.SameAs(controller.OmniWitness),
                    "比較は同じ Renderer のマテリアルだけを差し替えて行います。");
                Assert.That(controller.StandardWitness.GetComponent<MeshFilter>(), Is.Not.Null,
                    "同一物理表面点のHDR比較にはMeshFilterが必要です。");
                Assert.That(controller.OctaveStep,
                    Is.EqualTo(LightingVerificationController.ProductOctaveStep)
                        .Within(1.0e-6f));
                Assert.That(controller.CaptureCamera
                        .GetComponent<Omni.RadialCamera>().mode,
                    Is.EqualTo(Omni.RadialMode.SmoothLinearLog));
                Assert.That(controller.StandardWitnessMaterial.shader.name,
                    Is.EqualTo("Universal Render Pipeline/Lit"));
                Assert.That(controller.OmniWitnessMaterial.shader.name,
                    Does.Contain("Omni"));
                Assert.That(
                    AssetDatabase.GetAssetPath(
                        controller.OmniWitnessMaterial.shader),
                    Does.StartWith(
                        "Assets/Omni/Radial/Universal Render Pipeline/"));
                Renderer ceiling = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .Single(renderer => renderer.name == "Ceiling");
                Assert.That(ceiling.sharedMaterial.shader.name,
                    Does.Contain("Omni"),
                    "Ceiling は対数カメラ用 Shader を使用する必要があります。");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void RealtimeShadowScene_SeparatesNativeAndSceneBrgRoutes()
        {
            const string path =
                "Assets/Omni/Verification/Functions/Lighting/RealtimeShadows.unity";
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                MeshRenderer[] renderers = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
                    .ToArray();
                MeshRenderer[] standardNative = renderers
                    .Where(renderer => renderer.name.StartsWith("Standard Native"))
                    .ToArray();
                MeshRenderer[] omniNative = renderers
                    .Where(renderer => renderer.name.StartsWith("Omni Native"))
                    .ToArray();
                MeshRenderer[] omniBrg = renderers
                    .Where(renderer => renderer.name.StartsWith("Omni Scene BRG"))
                    .ToArray();

                Assert.That(standardNative, Has.Length.EqualTo(3));
                Assert.That(omniNative, Has.Length.EqualTo(3));
                Assert.That(omniBrg, Has.Length.EqualTo(3));
                Assert.That(standardNative, Has.All.Matches<MeshRenderer>(renderer =>
                    renderer.GetComponent<RadialSceneBatchRendererExclusion>() != null));
                Assert.That(omniNative, Has.All.Matches<MeshRenderer>(renderer =>
                    renderer.GetComponent<RadialSceneBatchRendererExclusion>() != null));
                Assert.That(omniBrg, Has.All.Matches<MeshRenderer>(renderer =>
                    renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null));
                Assert.That(standardNative, Has.All.Matches<MeshRenderer>(renderer =>
                    renderer.sharedMaterial.shader.name == "Universal Render Pipeline/Lit"));
                Assert.That(omniNative.Concat(omniBrg),
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.sharedMaterial.shader.name.StartsWith("Omni/Radial/")));

                Light directional = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Light>(true))
                    .Single(light => light.name == "Realtime Directional Shadow Light");
                Assert.That(directional.type, Is.EqualTo(LightType.Directional));
                Assert.That(directional.shadows, Is.Not.EqualTo(LightShadows.None));

                Camera radialCamera = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                    .Single(candidate =>
                        candidate.GetComponent<Omni.RadialCamera>() != null);
                Camera standardCamera = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                    .Single(candidate =>
                        candidate.name == "Standard Lighting Verification Camera");
                Assert.That(
                    Vector3.Distance(
                        standardCamera.transform.localPosition,
                        radialCamera.transform.localPosition),
                    Is.LessThan(1.0e-5f),
                    "StandardとRadialの影形状を比べるCamera位置が一致していません。");
                Assert.That(
                    Quaternion.Angle(
                        standardCamera.transform.localRotation,
                        radialCamera.transform.localRotation),
                    Is.LessThan(1.0e-4f),
                    "StandardとRadialの影形状を比べるCamera姿勢が一致していません。");
                Assert.That(
                    standardCamera.fieldOfView,
                    Is.EqualTo(radialCamera.fieldOfView).Within(1.0e-5f),
                    "StandardとRadialの影形状を比べるFOVが一致していません。");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void RealtimeShadowCapture_UsesRouteCameraAndSynchronizesBrgChanges()
        {
            string automationPath = Path.Combine(
                Application.dataPath,
                "Development/Tools/Editor/ProjectAutomation/OmniOpenEditorAutomation.cs");
            string source = File.ReadAllText(automationPath);
            int methodStart = source.IndexOf(
                "private static string CaptureRealtimeShadowVerification()",
                System.StringComparison.Ordinal);
            int methodEnd = source.IndexOf(
                "private static string CaptureTerminalShadowVerification()",
                methodStart,
                System.StringComparison.Ordinal);
            Assert.That(methodStart, Is.GreaterThanOrEqualTo(0));
            Assert.That(methodEnd, Is.GreaterThan(methodStart));
            string captureMethod = source.Substring(
                methodStart,
                methodEnd - methodStart);

            StringAssert.Contains(
                "\"Standard Lighting Verification Camera\"",
                captureMethod,
                "Standard Native経路をRadial Cameraで撮るとFail Closedと影差を混同します。");
            StringAssert.Contains(
                "Camera[] routeCameras",
                captureMethod,
                "各経路を同じ相対視点から撮るCamera計画が必要です。");
            StringAssert.Contains(
                "Transform[] routeRoots",
                captureMethod,
                "Logical Cameraを代理移動せず、各経路を同じ物理位置へ揃える必要があります。");
            StringAssert.Contains(
                "routeRoot.localPosition = alignedRootPosition",
                captureMethod,
                "経路ごとの横配置を影形状差へ混入させてはいけません。");
            StringAssert.DoesNotContain(
                "root.gameObject.SetActive(false)",
                captureMethod,
                "レーンの非アクティブ化はExclusion登録を外し、Standard MaterialをBRG候補へ混入させます。");
            StringAssert.Contains(
                "RadialSceneBatchRendererService.ProcessPendingChanges()",
                captureMethod,
                "BRG casterのON/OFFはCapture前にresidentへ同期する必要があります。");
            StringAssert.Contains(
                "useReceiverMask: false",
                captureMethod,
                "Projected sphere maskだけでは床の影形状を評価できません。");
        }

        [Test]
        public void ApvScene_HasSavedBakedDataAndSceneRegistration()
        {
            const string scenePath =
                "Assets/Omni/Verification/Functions/Lighting/AdaptiveProbeVolumes.unity";
            const string bakingSetPath =
                "Assets/Omni/Verification/Generated/Lighting/" +
                "AdaptiveProbeVolumes Baking Set.asset";
            ProbeVolumeBakingSet bakingSet =
                AssetDatabase.LoadAssetAtPath<ProbeVolumeBakingSet>(bakingSetPath);
            Assert.That(bakingSet, Is.Not.Null);
            Assert.That(bakingSet.HasBakedData(), Is.True,
                "APV Scene は未ベイクの Baking Set を受入済みにしてはいけません。");

            Scene existingScene = SceneManager.GetSceneByPath(scenePath);
            bool closeWhenDone = !existingScene.IsValid() || !existingScene.isLoaded;
            Scene scene = closeWhenDone
                ? EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive)
                : existingScene;
            try
            {
                LightingVerificationController controller = scene.GetRootGameObjects()
                    .SelectMany(root =>
                        root.GetComponentsInChildren<LightingVerificationController>(true))
                    .Single();
                Assert.That(controller.Feature,
                    Is.EqualTo(LightingVerificationFeature.AdaptiveProbeVolumes));
                Assert.That(controller.BakedDataAsset, Is.SameAs(bakingSet));
                Assert.That(controller.DescribeState(), Does.Contain("APV baked data ready"));

                ProbeVolumePerSceneData[] perSceneData = scene.GetRootGameObjects()
                    .SelectMany(root =>
                        root.GetComponentsInChildren<ProbeVolumePerSceneData>(true))
                    .ToArray();
                Assert.That(perSceneData, Has.Length.EqualTo(1));
                Assert.That(perSceneData[0].bakingSet, Is.SameAs(bakingSet));
            }
            finally
            {
                if (closeWhenDone)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void LightmapScene_HasSavedBakedLightmapData()
        {
            const string scenePath =
                "Assets/Omni/Verification/Functions/Lighting/Lightmaps.unity";
            UnityEditor.SceneManagement.SceneSetup[] previousSetup =
                EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene scene = EditorSceneManager.OpenScene(
                    scenePath,
                    OpenSceneMode.Single);
                LightmapData[] lightmaps = LightmapSettings.lightmaps;
                Assert.That(lightmaps, Is.Not.Null.And.Not.Empty,
                    "Lightmap Scene は未ベイクのまま受入済みにしてはいけません。");
                Assert.That(lightmaps.Any(data =>
                        data != null && data.lightmapColor != null),
                    Is.True,
                    "保存済みlightmap color textureが必要です。");
                Renderer[] renderers = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .ToArray();
                Assert.That(renderers.Any(renderer =>
                        renderer.lightmapIndex >= 0 &&
                        renderer.lightmapIndex < 0xFFFE),
                    Is.True,
                    "少なくとも1つのRendererへ保存済みlightmap indexが必要です。");
            }
            finally
            {
                if (previousSetup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
        }

        [Test]
        public void PhysicalTriangleProjection_StandardCameraMatchesDirectProjection()
        {
            var owner = new GameObject("Lighting projection standard camera");
            try
            {
                Camera camera = owner.AddComponent<Camera>();
                camera.aspect = 1.5f;
                camera.fieldOfView = 60f;
                Vector3 world0 = new(-2f, -1f, 5f);
                Vector3 world1 = new(4f, -1f, 30f);
                Vector3 world2 = new(0f, 3f, 10f);
                Vector3 barycentric = new(0.2f, 0.3f, 0.5f);
                Vector3 worldPoint = world0 * barycentric.x +
                    world1 * barycentric.y + world2 * barycentric.z;

                Assert.That(
                    LightingVerificationCaptureService.TryProjectPhysicalTrianglePoint(
                        camera, world0, world1, world2, barycentric,
                        out Vector3 actual),
                    Is.True);
                Vector3 expected = camera.WorldToViewportPoint(worldPoint);
                Assert.That(actual.x, Is.EqualTo(expected.x).Within(1.0e-5f));
                Assert.That(actual.y, Is.EqualTo(expected.y).Within(1.0e-5f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void TerminalShadowCapture_OnlyColorIsRequired()
        {
            var captureMethod = typeof(LightingVerificationCaptureService)
                .GetMethod(nameof(LightingVerificationCaptureService.CaptureHdr));
            Assert.That(captureMethod, Is.Not.Null);
            var inputRequirement = captureMethod.GetParameters()
                .Single(parameter => parameter.Name == "requireInputBuffers");
            Assert.That(inputRequirement.HasDefaultValue, Is.True);
            Assert.That(inputRequirement.DefaultValue, Is.EqualTo(true),
                "照明検証のDepth/Normals必須契約はデフォルトで維持します。");

            string automationPath = Path.Combine(
                Application.dataPath,
                "Development/Tools/Editor/ProjectAutomation/OmniOpenEditorAutomation.cs");
            string source = File.ReadAllText(automationPath);
            int methodStart = source.IndexOf(
                "private static string CaptureTerminalShadowVerification()");
            int methodEnd = source.IndexOf(
                "private static string EnableTerminalShadowNativeProxyCaster()",
                methodStart);
            Assert.That(methodStart, Is.GreaterThanOrEqualTo(0));
            Assert.That(methodEnd, Is.GreaterThan(methodStart));
            string terminalCapture = source.Substring(
                methodStart, methodEnd - methodStart);
            Assert.That(
                System.Text.RegularExpressions.Regex.Matches(
                    terminalCapture,
                    "requireInputBuffers: false").Count,
                Is.EqualTo(2),
                "Terminal shadow ON/OFFは色差検証であり、照明入力bufferを必須にしません。");
        }

        [Test]
        public void TerminalRuntimeScenes_AreInSharedBuildSceneList()
        {
            string[] enabledScenePaths = EditorBuildSettings.scenes
                .Where(scene => scene.enabled)
                .Select(scene => scene.path)
                .ToArray();
            string[] requiredScenePaths =
            {
                "Assets/Scenes/Terminal/TerminalScene.unity",
                "Assets/Scenes/Cockpit/CockpitScene.unity",
                "Assets/Scenes/Oasis/OasisScene.unity",
                "Assets/Scenes/Garden/GardenScene.unity"
            };

            foreach (string requiredScenePath in requiredScenePaths)
            {
                Assert.That(
                    enabledScenePaths,
                    Does.Contain(requiredScenePath),
                    requiredScenePath +
                    " はTerminalの実行時ロードに必要なため、共有Build Sceneリストへ登録してください。");
            }
        }

        [Test]
        public void PhysicalTriangleProjection_RadialCameraPreservesPhysicalPerspectiveWeights()
        {
            var owner = new GameObject("Lighting projection radial camera");
            try
            {
                Camera camera = owner.AddComponent<Camera>();
                camera.aspect = 1.5f;
                camera.fieldOfView = 60f;
                Omni.RadialCamera radial = owner.AddComponent<Omni.RadialCamera>();
                radial.mode = Omni.RadialMode.SmoothLinearLog;
                radial.autoRadialScale = false;
                radial.octaveStep = 1f;
                radial.SetIdentityViewScale();
                Vector3 world0 = new(-2f, -1f, 5f);
                Vector3 world1 = new(4f, -1f, 30f);
                Vector3 world2 = new(0f, 3f, 10f);
                Vector3 barycentric = new(0.2f, 0.3f, 0.5f);
                Vector3 worldPoint = world0 * barycentric.x +
                    world1 * barycentric.y + world2 * barycentric.z;

                Assert.That(
                    LightingVerificationCaptureService.TryProjectPhysicalPoint(
                        camera, worldPoint, out Vector3 directlyWarpedInterior),
                    Is.True);
                Assert.That(
                    LightingVerificationCaptureService.TryProjectPhysicalTrianglePoint(
                        camera, world0, world1, world2, barycentric,
                        out Vector3 rasterizedTrianglePoint),
                    Is.True);
                Assert.That(
                    Vector2.Distance(directlyWarpedInterior, rasterizedTrianglePoint),
                    Is.LessThan(1.0e-5f),
                    "Radial Litの同次object varyingは元の物理透視補間を復元します。");

                Assert.That(
                    LightingVerificationCaptureService.TryProjectPhysicalPoint(
                        camera, world0, out Vector3 projected0), Is.True);
                Assert.That(
                    LightingVerificationCaptureService.TryProjectPhysicalPoint(
                        camera, world1, out Vector3 projected1), Is.True);
                Assert.That(
                    LightingVerificationCaptureService.TryProjectPhysicalPoint(
                        camera, world2, out Vector3 projected2), Is.True);
                float weight0 = barycentric.x * camera.WorldToViewportPoint(world0).z;
                float weight1 = barycentric.y * camera.WorldToViewportPoint(world1).z;
                float weight2 = barycentric.z * camera.WorldToViewportPoint(world2).z;
                float weightSum = weight0 + weight1 + weight2;
                Vector2 expected = new(
                    (projected0.x * weight0 + projected1.x * weight1 +
                        projected2.x * weight2) / weightSum,
                    (projected0.y * weight0 + projected1.y * weight1 +
                        projected2.y * weight2) / weightSum);
                Assert.That(rasterizedTrianglePoint.x,
                    Is.EqualTo(expected.x).Within(1.0e-6f));
                Assert.That(rasterizedTrianglePoint.y,
                    Is.EqualTo(expected.y).Within(1.0e-6f));

                float radialWeight0 = barycentric.x * projected0.z;
                float radialWeight1 = barycentric.y * projected1.z;
                float radialWeight2 = barycentric.z * projected2.z;
                float radialWeightSum = radialWeight0 + radialWeight1 + radialWeight2;
                Vector2 radialDepthWeighted = new(
                    (projected0.x * radialWeight0 + projected1.x * radialWeight1 +
                        projected2.x * radialWeight2) / radialWeightSum,
                    (projected0.y * radialWeight0 + projected1.y * radialWeight1 +
                        projected2.y * radialWeight2) / radialWeightSum);
                Assert.That(
                    Vector2.Distance(rasterizedTrianglePoint, radialDepthWeighted),
                    Is.GreaterThan(1.0e-3f),
                    "Warp後のclip Wを使うと物理面上の別地点を比較してしまいます。");
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void LightingInputDiagnosticsShader_ExposesDepthAndNormalsPasses()
        {
            Shader shader = Shader.Find("Hidden/OmniVerification/LightingInputs");
            Assert.That(shader, Is.Not.Null,
                "Reflection Probe Captureは実GPUのDepth/Normal入力を観測できる必要があります。");

            var material = new Material(shader);
            try
            {
                Assert.That(material.FindPass("Depth"), Is.GreaterThanOrEqualTo(0));
                Assert.That(material.FindPass("Normals"), Is.GreaterThanOrEqualTo(0));
            }
            finally
            {
                Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void GlobalSsaoResource_UsesRadialPhysicalDepthAdapter()
        {
            Shader shader = Shader.Find("Hidden/Omni/ScreenSpaceAmbientOcclusion");
            Assert.That(shader, Is.Not.Null,
                "URP SSAOはRadial圧縮深度を物理eye depthへ戻すadapterを使う必要があります。");

            var material = new Material(shader);
            try
            {
                Assert.That(material.FindPass("SSAO_Occlusion"), Is.EqualTo(0));
                Assert.That(material.passCount, Is.EqualTo(11),
                    "URP 17.6 SSAOのpass index契約を維持する必要があります。");
            }
            finally
            {
                Object.DestroyImmediate(material);
            }

            const string globalSettingsPath =
                "Assets/Settings/UniversalRenderPipelineGlobalSettings.asset";
            string settings = File.ReadAllText(globalSettingsPath);
            Assert.That(settings, Does.Contain(
                "m_RasterizationShader: {fileID: 4800000, " +
                "guid: a8c4e579b7b146ef87915ef2db751102, type: 3}"));

            const string productRendererPath =
                "Assets/Settings/PC/PC_High_ScreenRenderer.asset";
            string productRenderer = File.ReadAllText(productRendererPath);
            Assert.That(productRenderer, Does.Contain(
                "m_Shader: {fileID: 4800000, " +
                "guid: a8c4e579b7b146ef87915ef2db751102, type: 3}"),
                "既存Renderer Featureのserialized shader参照も更新する必要があります。");
        }

    }
}
