using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Omni.Editor.BatchRendering;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    public static partial class LightingVerificationSceneBuilder
    {
        private const string SharedProbeFixtureMenu =
            "Window/Omni Development/Verification/Install Shared APV and Light Probe Fixture";
        internal const string WarmGiSourceName = "Warm GI Source";
        internal const string CoolGiSourceName = "Cool GI Source";

        /// <summary>
        /// 保存済みAPV検証Sceneのベイク参照を維持したまま、同じ球の周囲へ
        /// Legacy Light Probeの配置と共通空間契約だけを一度追加します。
        /// </summary>
        [MenuItem(SharedProbeFixtureMenu)]
        public static string InstallSharedAdaptiveProbeFixture()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorApplication.isCompiling ||
                Lightmapping.isRunning ||
                AdaptiveProbeVolumes.isRunning)
            {
                throw new InvalidOperationException(
                    "Stop Play Mode, compilation and lighting bakes before installing the shared probe fixture.");
            }

            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene loaded = SceneManager.GetSceneAt(index);
                if (loaded.IsValid() && loaded.isLoaded && loaded.isDirty)
                {
                    throw new InvalidOperationException(
                        "Refusing to replace a dirty Scene: " + loaded.path);
                }
            }

            string scenePath = LightingVerificationPaths.AdaptiveProbeVolumeScene;
            string sceneFile = Path.Combine(
                Directory.GetParent(Application.dataPath)?.FullName ??
                    throw new InvalidOperationException("Project root is unavailable."),
                scenePath.Replace('/', Path.DirectorySeparatorChar));
            byte[] originalSceneBytes = File.ReadAllBytes(sceneFile);
            ProbeAssetReferences originalReferences =
                ProbeAssetReferences.Read(scenePath);
            originalReferences.ValidateAssets();

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            Scene openedScene = default;
            bool saved = false;
            bool restoredSavedScene = false;
            try
            {
                openedScene = EditorSceneManager.OpenScene(
                    scenePath, OpenSceneMode.Single);
                if (!openedScene.IsValid() || !openedScene.isLoaded ||
                    !string.Equals(openedScene.path, scenePath,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "The saved APV verification Scene was not opened.");
                }

                LightingDataAsset originalLightingData =
                    AssetDatabase.LoadAssetAtPath<LightingDataAsset>(
                        originalReferences.LightingDataAssetPath);
                if (originalLightingData == null ||
                    Lightmapping.GetLightingDataAssetForScene(openedScene) !=
                        originalLightingData)
                {
                    throw new InvalidOperationException(
                        "The loaded APV Scene does not resolve its saved LightingDataAsset.");
                }

                Transform finiteRoot = ResolveSharedProbeFixtureRoot(openedScene);
                LightProbeGroup[] groups = openedScene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<LightProbeGroup>(true))
                    .ToArray();
                if (groups.Length > 1)
                {
                    throw new InvalidOperationException(
                        "The APV fixture has multiple LightProbeGroups; no group was added.");
                }
                if (groups.Length == 1)
                {
                    ValidateSharedProbeGroup(groups[0], finiteRoot);
                }

                ValidateExistingSharedProbeContracts(openedScene, finiteRoot);
                if (!OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                        finiteRoot.gameObject,
                        null,
                        recordUndo: false,
                        out bool contractChanged,
                        out string reason))
                {
                    throw new InvalidOperationException(
                        "Could not install the common APV and Legacy Light Probe contract: " +
                        reason);
                }

                bool groupAdded = groups.Length == 0;
                if (groupAdded)
                {
                    CreateLightProbeGrid(finiteRoot);
                    LightProbeGroup added =
                        finiteRoot.GetComponentInChildren<LightProbeGroup>(true);
                    ValidateSharedProbeGroup(added, finiteRoot);
                }

                LightingVerificationController[] apvControllers = openedScene
                    .GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<LightingVerificationController>(true))
                    .Where(controller => controller.Feature ==
                        LightingVerificationFeature.AdaptiveProbeVolumes)
                    .ToArray();
                if (apvControllers.Length != 1 ||
                    apvControllers[0].StandardWitness == null ||
                    apvControllers[0].StandardWitness != apvControllers[0].OmniWitness ||
                    apvControllers[0].StandardCaptureCamera == null ||
                    apvControllers[0].CaptureCamera == null)
                {
                    throw new InvalidOperationException(
                        "The saved APV Scene has no single paired-camera moving witness.");
                }
                LightingVerificationController apvController = apvControllers[0];
                LightingVerificationApvWitnessMotion motion =
                    apvController.GetComponent<LightingVerificationApvWitnessMotion>();
                bool motionAdded = motion == null;
                if (motionAdded)
                {
                    motion = apvController.gameObject.AddComponent<LightingVerificationApvWitnessMotion>();
                    motion.Configure(apvController, apvController.StandardWitness,
                        apvController.StandardCaptureCamera, apvController.CaptureCamera);
                }
                if (motion.Controller != apvController ||
                    motion.Witness != apvController.StandardWitness.transform ||
                    motion.StandardCamera != apvController.StandardCaptureCamera ||
                    motion.RadialCamera != apvController.CaptureCamera)
                {
                    throw new InvalidOperationException(
                        "The APV moving witness is wired to a different Camera or Renderer.");
                }

                // 以前のビルダーはbakingOutput(ベイク結果の出力)だけをBakedにしたため、保存済みSceneの
                // GI SourceはRealtimeのままで、APVとLegacy Light Probeには一様な環境光しか焼かれていませんでした。
                bool giSourcesChanged = EnsureBakedGiSources(finiteRoot);
                bool changed = contractChanged || groupAdded || motionAdded || giSourcesChanged;
                if (changed)
                {
                    // A new authoring LightProbeGroup may invalidate Unity's loaded
                    // LightingData association. Preserve the saved APV fixture binding.
                    if (Lightmapping.GetLightingDataAssetForScene(openedScene) !=
                        originalLightingData)
                    {
                        Lightmapping.SetLightingDataAssetForScene(
                            openedScene, originalLightingData);
                    }
                    EditorSceneManager.MarkSceneDirty(openedScene);
                    if (!EditorSceneManager.SaveScene(openedScene))
                    {
                        throw new InvalidOperationException(
                            "The shared APV and Light Probe fixture could not be saved.");
                    }
                    saved = true;
                }

                ProbeAssetReferences currentReferences =
                    ProbeAssetReferences.Read(scenePath);
                if (!originalReferences.Equals(currentReferences))
                {
                    // A successful SaveScene is not a valid commit if Unity changes
                    // one of the fixture's baked-data references. Restore exactly
                    // the clean file this operation opened before leaving the Editor.
                    File.WriteAllBytes(sceneFile, originalSceneBytes);
                    AssetDatabase.ImportAsset(
                        scenePath, ImportAssetOptions.ForceSynchronousImport);
                    restoredSavedScene = true;
                    throw new InvalidOperationException(
                        "The APV Baking Set, Scene GUID or LightingData reference changed during fixture installation.");
                }

                return "Shared APV and Light Probe fixture " +
                    (changed ? "installed" : "already valid") +
                    "; scene=" + scenePath +
                    "; probeGroupCount=1; movingWitness=True; giSources=Baked; bakedRoot=UnityWorldOrigin; saved=" + changed +
                    (giSourcesChanged ? "; rebakeRequired=True" : "");
            }
            finally
            {
                // A failed edit belongs only to this opened copy of the fixture.
                // Discard it before restoring the caller's clean Scene setup.
                if (openedScene.IsValid() && openedScene.isLoaded &&
                    (restoredSavedScene || (!saved && openedScene.isDirty)))
                {
                    EditorSceneManager.CloseScene(openedScene, true);
                }
                if (previousSetup.Length > 0)
                {
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                }
            }
        }

        /// <summary>暖色・寒色のGI Source(点光源2灯)をBakedにします。変更したらtrueです。</summary>
        private static bool EnsureBakedGiSources(Transform finiteRoot)
        {
            Light[] sources = FindGiSources(finiteRoot);
            bool changed = false;
            foreach (Light light in sources)
            {
                if (light.lightmapBakeType == LightmapBakeType.Baked)
                    continue;
                light.lightmapBakeType = LightmapBakeType.Baked;
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// GI Sourceが2灯ともBakedであることを要求します。Realtimeのままだと、APVとLegacy Light Probeに
        /// 位置で変わる間接光が入らず、比較は一様な環境光どうしの一致になってしまいます。
        /// </summary>
        internal static void RequireBakedGiSources(Transform finiteRoot)
        {
            foreach (Light light in FindGiSources(finiteRoot))
            {
                if (light.lightmapBakeType != LightmapBakeType.Baked)
                    throw new InvalidOperationException(
                        $"APV GI source {light.name} must be Baked (actual {light.lightmapBakeType}); " +
                        "run install-moving-apv-witness and rebake.");
            }
        }

        private static Light[] FindGiSources(Transform finiteRoot)
        {
            Light[] sources = finiteRoot.GetComponentsInChildren<Light>(true)
                .Where(light => light.name == WarmGiSourceName ||
                    light.name == CoolGiSourceName)
                .ToArray();
            if (sources.Length != 2 ||
                sources.Any(light => light.type != LightType.Point) ||
                sources.Count(light => light.name == WarmGiSourceName) != 1)
            {
                throw new InvalidOperationException(
                    "The APV fixture needs exactly one warm and one cool point GI source.");
            }
            return sources;
        }

        private static Transform ResolveSharedProbeFixtureRoot(Scene scene)
        {
            GameObject[] sceneRoots = scene.GetRootGameObjects();
            GameObject[] lightingRoots = sceneRoots.Where(root =>
                root.name == "Omni Lighting Space").ToArray();
            if (lightingRoots.Length != 1 ||
                lightingRoots[0].GetComponent<OmniLightingSpace>() == null)
            {
                throw new InvalidOperationException(
                    "The APV fixture needs exactly one Omni Lighting Space root.");
            }

            Transform[] finiteRoots = lightingRoots[0]
                .GetComponentsInChildren<Transform>(true)
                .Where(item => item.name == "Finite Bake Space" &&
                    item.parent == lightingRoots[0].transform)
                .ToArray();
            if (finiteRoots.Length != 1)
            {
                throw new InvalidOperationException(
                    "The APV fixture needs exactly one direct Finite Bake Space root.");
            }

            Transform finiteRoot = finiteRoots[0];
            LightingVerificationController[] controllers = sceneRoots
                .SelectMany(root => root.GetComponentsInChildren<
                    LightingVerificationController>(true))
                .Where(item => item.Feature ==
                    LightingVerificationFeature.AdaptiveProbeVolumes)
                .ToArray();
            if (controllers.Length != 1 ||
                controllers[0].gameObject.name != "APV Verification Controller" ||
                controllers[0].transform.parent != null)
            {
                throw new InvalidOperationException(
                    "The APV fixture needs exactly one named verification controller.");
            }

            LightingVerificationController controller = controllers[0];
            Renderer witness = controller.StandardWitness;
            if (witness == null ||
                witness != controller.OmniWitness ||
                witness.name != "Standard and Omni APV Witness" ||
                witness.transform.parent != finiteRoot ||
                witness.gameObject.scene != scene ||
                !witness.gameObject.activeSelf ||
                witness is not MeshRenderer ||
                witness.GetComponent<MeshFilter>()?.sharedMesh == null ||
                witness.GetComponent<SphereCollider>() == null ||
                (witness.transform.localPosition -
                    new Vector3(0f, 1.1f, 1.5f)).sqrMagnitude > 1.0e-8f ||
                (witness.transform.localScale -
                    Vector3.one * 2.05f).sqrMagnitude > 1.0e-8f ||
                witness.lightProbeUsage == LightProbeUsage.Off ||
                controller.StandardCaptureCamera == null ||
                controller.StandardCaptureCamera.transform.parent != finiteRoot ||
                controller.CaptureCamera == null ||
                controller.CaptureCamera.transform.parent != finiteRoot)
            {
                throw new InvalidOperationException(
                    "The APV witness sphere or paired cameras do not match the saved fixture.");
            }

            ProbeVolume[] apvVolumes = sceneRoots.SelectMany(root =>
                root.GetComponentsInChildren<ProbeVolume>(true)).ToArray();
            if (apvVolumes.Length != 1 ||
                apvVolumes[0].name != "Adaptive Probe Volume" ||
                apvVolumes[0].transform.parent != finiteRoot)
            {
                throw new InvalidOperationException(
                    "The saved fixture must contain exactly one APV ProbeVolume under Finite Bake Space.");
            }

            return finiteRoot;
        }

        private static void ValidateSharedProbeGroup(
            LightProbeGroup group, Transform finiteRoot)
        {
            if (group == null ||
                group.gameObject.name != "Dynamic Receiver Light Probes" ||
                group.transform.parent != finiteRoot)
            {
                throw new InvalidOperationException(
                    "The existing LightProbeGroup is not the shared fixture group.");
            }

            Vector3[] positions = group.probePositions;
            if (positions == null || positions.Length != 18)
            {
                throw new InvalidOperationException(
                    "The shared LightProbeGroup must have exactly 18 probe positions.");
            }

            int index = 0;
            for (int y = 0; y < 2; y++)
            for (int z = 0; z < 3; z++)
            for (int x = 0; x < 3; x++)
            {
                Vector3 expected = new Vector3(
                    (x - 1) * 4f, 0.75f + y * 2.5f, z * 3f);
                if ((positions[index++] - expected).sqrMagnitude > 1.0e-8f)
                {
                    throw new InvalidOperationException(
                        "The shared LightProbeGroup positions differ from the fixture grid.");
                }
            }
        }

        private static void ValidateExistingSharedProbeContracts(
            Scene scene, Transform finiteRoot)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (OmniAdaptiveProbeVolumeSpaceRequirement requirement in
                    root.GetComponentsInChildren<
                        OmniAdaptiveProbeVolumeSpaceRequirement>(true))
                {
                    if (requirement.transform != finiteRoot ||
                        requirement.ExpectedBakedSpaceRoot != null)
                    {
                        throw new InvalidOperationException(
                            "An existing APV space contract conflicts with the shared fixture root.");
                    }
                }

                foreach (OmniLightProbeSpaceRequirement requirement in
                    root.GetComponentsInChildren<OmniLightProbeSpaceRequirement>(true))
                {
                    if (requirement.transform != finiteRoot ||
                        requirement.ExpectedBakedSpaceRoot != null)
                    {
                        throw new InvalidOperationException(
                            "An existing Legacy Light Probe contract conflicts with the shared fixture root.");
                    }
                }

                foreach (OmniLightProbeSpace space in
                    root.GetComponentsInChildren<OmniLightProbeSpace>(true))
                {
                    if (space.transform != finiteRoot ||
                        space.BakedSpaceRoot != null)
                    {
                        throw new InvalidOperationException(
                            "An existing Light Probe space mapping conflicts with the shared fixture root.");
                    }
                }

                foreach (OmniAdaptiveProbeVolumeSpace space in
                    root.GetComponentsInChildren<OmniAdaptiveProbeVolumeSpace>(true))
                {
                    if (space.transform != finiteRoot)
                    {
                        throw new InvalidOperationException(
                            "An existing APV mapping conflicts with the shared fixture root.");
                    }
                }
            }
        }

        private readonly struct ProbeAssetReferences : IEquatable<ProbeAssetReferences>
        {
            private readonly string lightingData;
            private readonly string bakingSet;
            private readonly string sceneGuid;

            private ProbeAssetReferences(
                string lightingData, string bakingSet, string sceneGuid)
            {
                this.lightingData = lightingData;
                this.bakingSet = bakingSet;
                this.sceneGuid = sceneGuid;
            }

            internal string LightingDataAssetPath =>
                AssetDatabase.GUIDToAssetPath(ReadGuid(lightingData));

            internal static ProbeAssetReferences Read(string scenePath)
            {
                string projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
                if (string.IsNullOrEmpty(projectRoot))
                {
                    throw new InvalidOperationException(
                        "Could not resolve the Unity project root.");
                }

                string sceneFile = Path.Combine(projectRoot,
                    scenePath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(sceneFile))
                {
                    throw new FileNotFoundException(
                        "The saved APV fixture Scene is missing.", sceneFile);
                }

                string yaml = File.ReadAllText(sceneFile);
                return new ProbeAssetReferences(
                    ReadUniqueField(yaml, "m_LightingDataAsset"),
                    ReadUniqueField(yaml, "serializedBakingSet"),
                    ReadUniqueField(yaml, "sceneGUID"));
            }

            internal void ValidateAssets()
            {
                string lightingGuid = ReadGuid(lightingData);
                string bakingGuid = ReadGuid(bakingSet);
                string expectedBakingGuid =
                    AssetDatabase.AssetPathToGUID(ApvBakingSetPath);
                if (string.IsNullOrEmpty(lightingGuid) ||
                    AssetDatabase.LoadAssetAtPath<LightingDataAsset>(
                        LightingDataAssetPath) == null ||
                    string.IsNullOrEmpty(expectedBakingGuid) ||
                    !string.Equals(bakingGuid, expectedBakingGuid,
                        StringComparison.OrdinalIgnoreCase) ||
                    AssetDatabase.LoadAssetAtPath<ProbeVolumeBakingSet>(
                        ApvBakingSetPath) == null ||
                    string.IsNullOrEmpty(sceneGuid))
                {
                    throw new InvalidOperationException(
                        "The APV fixture must retain resolvable LightingData and its expected Baking Set.");
                }
            }

            public bool Equals(ProbeAssetReferences other) =>
                string.Equals(lightingData, other.lightingData,
                    StringComparison.Ordinal) &&
                string.Equals(bakingSet, other.bakingSet,
                    StringComparison.Ordinal) &&
                string.Equals(sceneGuid, other.sceneGuid,
                    StringComparison.Ordinal);

            private static string ReadUniqueField(string yaml, string field)
            {
                MatchCollection matches = Regex.Matches(yaml,
                    @"(?m)^[ \t]*" + Regex.Escape(field) +
                    @":[ \t]*(?<value>[^\r\n]+)");
                if (matches.Count != 1)
                {
                    throw new InvalidOperationException(
                        "Expected exactly one serialized " + field +
                        " in the saved APV fixture Scene.");
                }
                return matches[0].Groups["value"].Value.Trim();
            }

            private static string ReadGuid(string reference)
            {
                Match match = Regex.Match(reference,
                    @"\bguid:[ \t]*(?<guid>[0-9a-fA-F]{32})");
                return match.Success ? match.Groups["guid"].Value : string.Empty;
            }
        }
    }
}
