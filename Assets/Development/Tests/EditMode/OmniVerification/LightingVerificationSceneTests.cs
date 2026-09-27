using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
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
                "Assets/Omni/Verification/Functions/Lighting/TerminalShadowIsolation.unity",
                "Assets/Omni/Verification/Functions/Lighting/TerminalLightingRegression.unity",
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
        public void TerminalLightingScene_HasIndependentLightingContributionsAndRoutes()
        {
            Assert.That(
                LightingVerificationPaths.SceneFor(
                    LightingVerificationFeature.TerminalLighting),
                Is.EqualTo(LightingVerificationPaths.TerminalLightingScene));

            Scene scene = EditorSceneManager.OpenScene(
                LightingVerificationPaths.TerminalLightingScene,
                OpenSceneMode.Additive);
            try
            {
                LightingVerificationController controller = scene.GetRootGameObjects()
                    .SelectMany(root =>
                        root.GetComponentsInChildren<LightingVerificationController>(true))
                    .Single();
                Assert.That(controller.Feature,
                    Is.EqualTo(LightingVerificationFeature.TerminalLighting));
                Assert.That(controller.CaptureCamera, Is.Not.Null);
                Assert.That(controller.StandardCaptureCamera, Is.Not.Null);
                Assert.That(controller.CaptureCamera,
                    Is.Not.SameAs(controller.StandardCaptureCamera));
                Assert.That(
                    controller.CaptureCamera.GetComponent<Omni.RadialCamera>(),
                    Is.Not.Null);
                Assert.That(
                    controller.StandardCaptureCamera.GetComponent<Omni.RadialCamera>(),
                    Is.Null);

                Renderer[] renderers = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .ToArray();
                Assert.That(renderers.Any(renderer =>
                    renderer.name == "Terminal Lighting Wall"), Is.True);
                Assert.That(renderers.Any(renderer =>
                    renderer.name == "Terminal Lighting Floor"), Is.True);
                Assert.That(renderers.Any(renderer =>
                    renderer.name == "Terminal Lighting Metal Witness"), Is.True);
                Assert.That(renderers.Any(renderer =>
                    renderer.name == "Terminal Lighting Shadow Caster"), Is.True);
                Assert.That(renderers.Any(renderer =>
                    renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null),
                    Is.True,
                    "Scene BRG resident候補が少なくとも1つ必要です。");

                Light directional = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Light>(true))
                    .Single(light => light.type == LightType.Directional);
                Assert.That(directional.shadows, Is.Not.EqualTo(LightShadows.None));
                Assert.That(scene.GetRootGameObjects()
                        .SelectMany(root =>
                            root.GetComponentsInChildren<ReflectionProbe>(true)),
                    Is.Not.Empty);
                Assert.That(scene.GetRootGameObjects()
                        .SelectMany(root =>
                            root.GetComponentsInChildren<ProbeVolume>(true)),
                    Is.Not.Empty);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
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
                "standardParkingPosition",
                captureMethod,
                "比較対象外routeはExclusionを維持したままfar外へ退避する必要があります。");
            StringAssert.Contains(
                "Terminal shadow isolation Omni BRG route did not activate.",
                captureMethod,
                "BRG fallback画像をScene BRGの合格証拠にしてはいけません。");
            StringAssert.Contains(
                "\" Near\", StringComparison.Ordinal",
                captureMethod,
                "16/64/128のstress段階はNear, Mid, Remoteの順を明示する必要があります。");
            StringAssert.Contains(
                "RadialSceneBatchRendererService.ProcessPendingChanges()",
                captureMethod,
                "BRG casterのON/OFFはCapture前にresidentへ同期する必要があります。");
            StringAssert.Contains(
                "useReceiverMask: false",
                captureMethod,
                "Projected sphere maskだけでは床の影形状を評価できません。");
            StringAssert.Contains(
                "LightingVerificationController.StressOctaveStep",
                captureMethod,
                "Terminal実インスタンスはoctaveStep=0.01でもNative/BRGを比較する必要があります。");
            StringAssert.Contains(
                "octaveStep={octaveStep:R}",
                captureMethod,
                "Terminal影の証跡には実際に比較したoctaveStepを記録する必要があります。");
        }

        [Test]
        public void TerminalShadowIsolationScene_HasTerminalScaleAndBrgStressControls()
        {
            const string path =
                "Assets/Omni/Verification/Functions/Lighting/TerminalShadowIsolation.unity";
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                MeshRenderer[] renderers = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
                    .ToArray();
                MeshRenderer[] standardNative = renderers
                    .Where(renderer =>
                        renderer.name.StartsWith("Terminal Standard Native"))
                    .ToArray();
                MeshRenderer[] omniNative = renderers
                    .Where(renderer =>
                        renderer.name.StartsWith("Terminal Omni Native"))
                    .ToArray();
                MeshRenderer[] omniBrg = renderers
                    .Where(renderer =>
                        renderer.name.StartsWith("Terminal Omni Scene BRG"))
                    .ToArray();
                Transform materialBallNativeRoot = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(candidate =>
                        candidate.name == "Terminal Ball Mesh Omni Native");
                Transform materialBallBrgRoot = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(candidate =>
                        candidate.name == "Terminal Ball Mesh Omni Scene BRG");
                Transform terminalMaterialsNativeRoot = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(candidate =>
                        candidate.name == "Terminal Ball Materials Omni Native");
                Transform terminalMaterialsBrgRoot = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(candidate =>
                        candidate.name == "Terminal Ball Materials Omni Scene BRG");
                Transform terminalFloorNativeRoot = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(candidate =>
                        candidate.name == "Terminal Ball And Floor Omni Native");
                Transform terminalFloorBrgRoot = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(candidate =>
                        candidate.name == "Terminal Ball And Floor Omni Scene BRG");
                Transform mainRoomNativeRoot = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(candidate =>
                        candidate.name == "Terminal MainRoom Residents Omni Native");
                Transform mainRoomBrgRoot = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(candidate =>
                        candidate.name == "Terminal MainRoom Residents Omni Scene BRG");
                Transform savedSceneNativeRoot = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(candidate =>
                        candidate.name == "Terminal Saved Scene Omni Native");
                Transform savedSceneBrgRoot = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(candidate =>
                        candidate.name == "Terminal Saved Scene Omni Scene BRG");
                MeshRenderer[] materialBallNative = materialBallNativeRoot
                    .Find("Terminal Ball Mesh Omni Native Caster")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] materialBallBrg = materialBallBrgRoot
                    .Find("Terminal Ball Mesh Omni Scene BRG Caster")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] terminalMaterialsNative = terminalMaterialsNativeRoot
                    .Find("Terminal Ball Materials Omni Native Caster")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] terminalMaterialsBrg = terminalMaterialsBrgRoot
                    .Find("Terminal Ball Materials Omni Scene BRG Caster")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] terminalFloorNativeCasters = terminalFloorNativeRoot
                    .Find("Terminal Ball And Floor Omni Native Caster")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] terminalFloorBrgCasters = terminalFloorBrgRoot
                    .Find("Terminal Ball And Floor Omni Scene BRG Caster")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer terminalFloorNative = terminalFloorNativeRoot
                    .Find("Terminal Ball And Floor Omni Native Receiver Floor")
                    .GetComponent<MeshRenderer>();
                MeshRenderer terminalFloorBrg = terminalFloorBrgRoot
                    .Find("Terminal Ball And Floor Omni Scene BRG Receiver Floor")
                    .GetComponent<MeshRenderer>();
                MeshRenderer[] mainRoomNativeCasters = mainRoomNativeRoot
                    .Find("Terminal MainRoom Residents Omni Native Caster")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] mainRoomBrgCasters = mainRoomBrgRoot
                    .Find("Terminal MainRoom Residents Omni Scene BRG Caster")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] mainRoomNativeResidents = mainRoomNativeRoot
                    .Find("Terminal MainRoom Residents Omni Native MainRoom Residents")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] mainRoomBrgResidents = mainRoomBrgRoot
                    .Find("Terminal MainRoom Residents Omni Scene BRG MainRoom Residents")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] savedSceneNativeCasters = savedSceneNativeRoot
                    .Find("Terminal Saved Scene Omni Native Caster")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] savedSceneBrgCasters = savedSceneBrgRoot
                    .Find("Terminal Saved Scene Omni Scene BRG Caster")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] savedSceneNativeRoom = savedSceneNativeRoot
                    .Find("Terminal Saved Scene Omni Native MainRoom Snapshot")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer[] savedSceneBrgRoom = savedSceneBrgRoot
                    .Find("Terminal Saved Scene Omni Scene BRG MainRoom Snapshot")
                    .GetComponentsInChildren<MeshRenderer>(true);
                MeshRenderer savedSceneNativeFloor = savedSceneNativeRoom.Single(
                    renderer => renderer.name ==
                        "Terminal Saved Scene Omni Native Receiver Floor");
                MeshRenderer savedSceneBrgFloor = savedSceneBrgRoom.Single(
                    renderer => renderer.name ==
                        "Terminal Saved Scene Omni Scene BRG Receiver Floor");
                MeshRenderer[] stress = renderers
                    .Where(renderer => renderer.name.Contains(" BRG Stress "))
                    .ToArray();

                Assert.That(standardNative, Has.Length.EqualTo(3));
                Assert.That(omniNative, Has.Length.EqualTo(3));
                Assert.That(omniBrg, Has.Length.EqualTo(3));
                Assert.That(materialBallNative, Has.Length.EqualTo(11));
                Assert.That(materialBallBrg, Has.Length.EqualTo(11));
                Assert.That(terminalMaterialsNative, Has.Length.EqualTo(11));
                Assert.That(terminalMaterialsBrg, Has.Length.EqualTo(11));
                Assert.That(terminalFloorNativeCasters, Has.Length.EqualTo(11));
                Assert.That(terminalFloorBrgCasters, Has.Length.EqualTo(11));
                Assert.That(mainRoomNativeCasters, Has.Length.EqualTo(11));
                Assert.That(mainRoomBrgCasters, Has.Length.EqualTo(11));
                Assert.That(mainRoomNativeResidents.Length, Is.GreaterThan(10));
                Assert.That(mainRoomBrgResidents.Length,
                    Is.EqualTo(mainRoomNativeResidents.Length));
                Assert.That(savedSceneNativeCasters, Has.Length.EqualTo(11));
                Assert.That(savedSceneBrgCasters, Has.Length.EqualTo(11));
                Assert.That(savedSceneNativeRoom.Length, Is.GreaterThan(10));
                Assert.That(savedSceneBrgRoom.Length,
                    Is.EqualTo(savedSceneNativeRoom.Length));
                Assert.That(stress, Has.Length.EqualTo(128));
                Assert.That(standardNative.Concat(omniNative),
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() != null));
                Assert.That(materialBallNative,
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() != null));
                Assert.That(omniBrg.Concat(stress),
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null));
                Assert.That(materialBallBrg,
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null));
                Assert.That(terminalMaterialsNative,
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() != null));
                Assert.That(terminalMaterialsBrg,
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null));
                Assert.That(terminalFloorNativeCasters.Append(terminalFloorNative),
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() != null));
                Assert.That(terminalFloorBrgCasters.Append(terminalFloorBrg),
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null));
                Assert.That(mainRoomNativeResidents,
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() != null));
                Assert.That(mainRoomBrgResidents,
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null));
                Assert.That(savedSceneNativeCasters.Concat(savedSceneNativeRoom),
                    Has.All.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() != null));
                Assert.That(savedSceneBrgCasters.Concat(savedSceneBrgRoom),
                    Has.Some.Matches<MeshRenderer>(renderer =>
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null));
                Assert.That(savedSceneNativeRoom,
                    Has.Some.Matches<MeshRenderer>(renderer =>
                        GameObjectUtility.GetStaticEditorFlags(renderer.gameObject) != 0));
                Assert.That(mainRoomNativeResidents.Concat(mainRoomBrgResidents),
                    Has.All.Matches<MeshRenderer>(renderer =>
                        AssetDatabase.GetAssetPath(
                            renderer.GetComponent<MeshFilter>().sharedMesh) ==
                        "Assets/Scenes/Terminal/Art/Architechture/Meshes/" +
                        "MainRoom_Mesh.fbx"));
                Assert.That(materialBallNative.Concat(materialBallBrg),
                    Has.All.Matches<MeshRenderer>(renderer =>
                    {
                        MeshFilter filter = renderer.GetComponent<MeshFilter>();
                        return filter != null &&
                               AssetDatabase.GetAssetPath(filter.sharedMesh) ==
                               "Assets/Scenes/Terminal/Art/Props/Meshes/" +
                               "UnityMaterialBall_Mesh.fbx";
                    }));
                string[] expectedTerminalMaterialPaths =
                {
                    "Assets/Radial/Project/Scenes/Terminal/Art/Props/Materials/" +
                    "Brass_Mat.mat",
                    "Assets/Radial/Project/Scenes/Terminal/Art/Props/Materials/" +
                    "PlasticBlackSmooth_Mat.mat",
                    "Assets/Radial/Project/Scenes/Terminal/Art/Props/Materials/" +
                    "PlasticWhiteRough_Mat.mat",
                    "Assets/Radial/Project/Scenes/Terminal/Art/Props/Meshes/" +
                    "UnityMaterialBall_Mesh_Materials/Mat2.mat",
                };
                string[] actualTerminalMaterialPaths = terminalMaterialsNative
                    .Concat(terminalMaterialsBrg)
                    .SelectMany(renderer => renderer.sharedMaterials)
                    .Select(AssetDatabase.GetAssetPath)
                    .Distinct()
                    .OrderBy(path => path, System.StringComparer.Ordinal)
                    .ToArray();
                Assert.That(
                    actualTerminalMaterialPaths,
                    Is.EquivalentTo(expectedTerminalMaterialPaths));
                Assert.That(
                    AssetDatabase.GetAssetPath(
                        terminalFloorNative.GetComponent<MeshFilter>().sharedMesh),
                    Is.EqualTo(
                        "Assets/Scenes/Terminal/Art/Architechture/Meshes/" +
                        "MainRoom_Mesh.fbx"));
                Assert.That(
                    AssetDatabase.GetAssetPath(terminalFloorNative.sharedMaterial),
                    Is.EqualTo(
                        "Assets/Radial/Project/Scenes/Terminal/Art/Architechture/" +
                        "Materials/ConcreteFloor_01_Mat.mat"));
                Assert.That(
                    AssetDatabase.GetAssetPath(terminalFloorBrg.sharedMaterial),
                    Is.EqualTo(
                        "Assets/Radial/Project/Scenes/Terminal/Art/Architechture/" +
                        "Materials/ConcreteFloor_01_Mat.mat"));
                Assert.That(
                    AssetDatabase.GetAssetPath(
                        savedSceneNativeFloor.GetComponent<MeshFilter>().sharedMesh),
                    Is.EqualTo(
                        "Assets/Scenes/Terminal/Art/Architechture/Meshes/" +
                        "MainRoom_Mesh.fbx"));
                string savedSceneFloorMaterialPath =
                    AssetDatabase.GetAssetPath(savedSceneNativeFloor.sharedMaterial);
                Assert.That(
                    savedSceneFloorMaterialPath,
                    Does.StartWith(
                        "Assets/Radial/Project/Scenes/Terminal/Art/Architechture/" +
                        "Materials/ConcreteFloor_"));
                Assert.That(
                    AssetDatabase.GetAssetPath(savedSceneBrgFloor.sharedMaterial),
                    Is.EqualTo(savedSceneFloorMaterialPath));
                Assert.That(stress, Has.All.Matches<MeshRenderer>(renderer =>
                    renderer.shadowCastingMode == ShadowCastingMode.On));

                Camera radialCamera = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                    .Single(candidate => candidate.GetComponent<Omni.RadialCamera>() != null);
                Assert.That(radialCamera.transform.position.z, Is.LessThan(-2400f));
                Assert.That(radialCamera.farClipPlane, Is.EqualTo(100f).Within(1.0e-5f));
                foreach (MeshRenderer[] route in new[]
                         {
                             standardNative,
                             omniNative,
                             omniBrg,
                         })
                {
                    MeshRenderer caster = route.Single(renderer =>
                        renderer.name.EndsWith(
                            " Caster", System.StringComparison.Ordinal));
                    MeshRenderer wall = route.Single(renderer =>
                        renderer.name.EndsWith(
                            " Receiver Wall", System.StringComparison.Ordinal));
                    float casterDepth = Vector3.Dot(
                        caster.bounds.center - radialCamera.transform.position,
                        radialCamera.transform.forward);
                    float wallDepth = Vector3.Dot(
                        wall.bounds.center - radialCamera.transform.position,
                        radialCamera.transform.forward);
                    Assert.That(wallDepth, Is.GreaterThan(casterDepth),
                        route[0].name +
                        " の壁がTerminal cameraとcasterの間を遮蔽しています。");
                }

                Light directional = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Light>(true))
                    .Single(light => light.name == "Terminal Isolation Directional Light");
                Assert.That(directional.type, Is.EqualTo(LightType.Directional));
                Assert.That(directional.intensity, Is.EqualTo(5f).Within(1.0e-5f));
                Assert.That(directional.shadows, Is.EqualTo(LightShadows.Soft));
                Assert.That(directional.shadowBias, Is.EqualTo(0.05f).Within(1.0e-5f));
                Assert.That(directional.shadowNormalBias, Is.EqualTo(0.4f).Within(1.0e-5f));
                Assert.That(directional.lightmapBakeType, Is.EqualTo(LightmapBakeType.Mixed));
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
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

        /// <summary>
        /// APVの暖色・寒色GI SourceはBakedで、動くWitnessは同じ球とStandard/Radialの対のCameraへ配線されます。
        /// GI SourceがRealtimeだとAPVとLegacy Light Probeに一様な環境光しか焼かれず、
        /// 暖色から寒色への変化はリアルタイムの直射だけになります(2026-09-25に観測)。
        /// </summary>
        [Test]
        public void ApvScene_HasBakedGiSourcesAndPairedMovingWitness()
        {
            const string scenePath =
                "Assets/Omni/Verification/Functions/Lighting/AdaptiveProbeVolumes.unity";
            Scene existingScene = SceneManager.GetSceneByPath(scenePath);
            bool closeWhenDone = !existingScene.IsValid() || !existingScene.isLoaded;
            Scene scene = closeWhenDone
                ? EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive)
                : existingScene;
            try
            {
                Light[] sources = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Light>(true))
                    .Where(light => light.name == "Warm GI Source" ||
                        light.name == "Cool GI Source")
                    .ToArray();
                Assert.That(sources, Has.Length.EqualTo(2));
                foreach (Light source in sources)
                {
                    Assert.That(source.type, Is.EqualTo(LightType.Point), source.name);
                    Assert.That(source.lightmapBakeType, Is.EqualTo(LightmapBakeType.Baked),
                        source.name + " は APV へ間接光を焼く Baked 光源です。");
                }

                LightingVerificationController controller = scene.GetRootGameObjects()
                    .SelectMany(root =>
                        root.GetComponentsInChildren<LightingVerificationController>(true))
                    .Single(item => item.Feature ==
                        LightingVerificationFeature.AdaptiveProbeVolumes);
                LightingVerificationApvWitnessMotion motion =
                    controller.GetComponent<LightingVerificationApvWitnessMotion>();
                Assert.That(motion, Is.Not.Null);
                Assert.That(motion.Controller, Is.SameAs(controller));
                Assert.That(motion.Witness, Is.SameAs(controller.StandardWitness.transform));
                Assert.That(controller.OmniWitness, Is.SameAs(controller.StandardWitness));
                Assert.That(motion.StandardCamera, Is.SameAs(controller.StandardCaptureCamera));
                Assert.That(motion.RadialCamera, Is.SameAs(controller.CaptureCamera));
                Assert.That(Vector3.Distance(motion.WarmLocalPosition, motion.CoolLocalPosition),
                    Is.GreaterThan(1f));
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
                "private static string CaptureTerminalBallShadowVerification(",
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

            int ballMethodStart = methodEnd;
            int ballMethodEnd = source.IndexOf(
                "private static MeshRenderer CreateTerminalStandardShadowReceiverProxy(",
                ballMethodStart);
            Assert.That(ballMethodEnd, Is.GreaterThan(ballMethodStart));
            string terminalBallCapture = source.Substring(
                ballMethodStart,
                ballMethodEnd - ballMethodStart);
            Assert.That(
                System.Text.RegularExpressions.Regex.Matches(
                    terminalBallCapture,
                    "requireInputBuffers: false").Count,
                Is.EqualTo(2),
                "Terminal ball shadow ON/OFFも色差検証であり、照明入力bufferを必須にしません。");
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
        public void TerminalRadialLitShader_ImportsShadowCasterPass()
        {
            const string shaderPath =
                "Assets/Omni/Radial/Universal Render Pipeline/Shaders/Lit.shader";
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            Assert.That(shader, Is.Not.Null, shaderPath + " を読み込めません。");

            // Material.FindPass は SRP が未初期化の batch EditMode では fallback の
            // 1 pass だけを返す。専用Cameraの空描画で実際のURPを初期化して検査する。
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            RenderPipelineAsset productPipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(
                "Assets/Settings/PC/PC_High.asset");
            Assert.That(productPipeline, Is.Not.Null);
            var owner = new GameObject("Terminal ShadowCaster Pass Probe")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            var target = new RenderTexture(16, 16, 16);
            Material material = null;
            try
            {
                QualitySettings.renderPipeline = productPipeline;
                Camera camera = owner.AddComponent<Camera>();
                camera.enabled = false;
                camera.cullingMask = 0;
                Assert.That(target.Create(), Is.True);
                var request = new UniversalRenderPipeline.SingleCameraRequest
                {
                    destination = target
                };
                Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
                RenderPipeline.SubmitRenderRequest(camera, request);
                Assert.That(RenderPipelineManager.currentPipeline, Is.Not.Null);

                material = new Material(shader);
                string passNames = string.Join(
                    ", ",
                    Enumerable.Range(0, material.passCount)
                        .Select(material.GetPassName));
                Assert.That(
                    material.FindPass("ShadowCaster"),
                    Is.GreaterThanOrEqualTo(0),
                    $"TerminalのRadial LitはShadowCaster passを公開する必要があります。" +
                    $" passCount={material.passCount}, passes=[{passNames}]");
            }
            finally
            {
                if (material != null) Object.DestroyImmediate(material);
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(owner);
                QualitySettings.renderPipeline = previousPipeline;
            }
        }

        [Test]
        public void LightingController_DisableWithoutOwnedOverride_KeepsCurrentPipeline()
        {
            const string pipelinePath = "Assets/Settings/PC/PC_High.asset";
            RenderPipelineAsset pipeline =
                AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(pipelinePath);
            Assert.That(pipeline, Is.Not.Null, pipelinePath + " を読み込めません。");

            RenderPipelineAsset previous = QualitySettings.renderPipeline;
            var owner = new GameObject("Unowned lighting pipeline override");
            owner.SetActive(false);
            try
            {
                LightingVerificationController controller =
                    owner.AddComponent<LightingVerificationController>();
                typeof(LightingVerificationController)
                    .GetField(
                        "requiredPipelineAsset",
                        System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(controller, pipeline);

                QualitySettings.renderPipeline = pipeline;
                typeof(LightingVerificationController)
                    .GetMethod(
                        "OnDisable",
                        System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(controller, null);

                Assert.That(
                    QualitySettings.renderPipeline,
                    Is.SameAs(pipeline),
                    "OnEnableで取得していないPipelineをOnDisableでnullへ復元してはいけません。");
            }
            finally
            {
                QualitySettings.renderPipeline = previous;
                Object.DestroyImmediate(owner);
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
        public void GlobalSsaoResource_UsesGeneratedRadialAndStandardCompatibleShader()
        {
            const string generatedPath =
                "Assets/Omni/Radial/Universal Render Pipeline/Shaders/Utils/" +
                "ScreenSpaceAmbientOcclusion.shader";
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            Assert.That(shader, Is.Not.Null, generatedPath);
            Assert.That(
                shader.name,
                Is.EqualTo("Hidden/Omni/Radial Screen Space Ambient Occlusion"));
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);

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

            string guid = AssetDatabase.AssetPathToGUID(generatedPath);
            Assert.That(guid, Is.Not.Empty);
            const string globalSettingsPath =
                "Assets/Settings/UniversalRenderPipelineGlobalSettings.asset";
            string settings = File.ReadAllText(globalSettingsPath);
            Assert.That(settings, Does.Contain("guid: " + guid),
                "URP core resourceは生成済みRadial/Standard互換SSAOへ接続します。");

            Shader standard = Shader.Find(
                "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion");
            Assert.That(standard, Is.Not.Null,
                "Radial無効時の標準URP shader fallbackも維持します。");
            Assert.That(
                AssetDatabase.LoadAssetAtPath<Shader>(
                    "Assets/Omni/Runtime/Sharders/" +
                    "RadialScreenSpaceAmbientOcclusion.shader"),
                Is.Null,
                "生成器を迂回する撤回済み手書きSSAOを再導入してはいけません。");
        }

    }
}
