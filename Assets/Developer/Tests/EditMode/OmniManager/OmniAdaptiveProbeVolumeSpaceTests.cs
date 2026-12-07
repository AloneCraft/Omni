using System.Collections.Generic;
using NUnit.Framework;
using Omni.Editor.BatchRendering;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>APVの表示空間移動が公式worldOffsetへ安全に反映される契約を固定します。</summary>
    [TestFixture]
    public sealed class OmniAdaptiveProbeVolumeSpaceTests
    {
        private readonly List<Scene> m_TestScenes = new();
        private readonly List<string> m_TestScenePaths = new();
        private Scene m_PreviousActiveScene;
        private string m_TemporaryAnchorPath;

        [OneTimeSetUp]
        public void PrepareSceneAnchor()
        {
            Scene active = SceneManager.GetActiveScene();
            if (Application.isBatchMode)
            {
                // Command-line tests have no user-owned Scene to preserve.
                active = EditorSceneManager.NewScene(
                    NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
            if (SceneManager.sceneCount != 1 || !active.IsValid() ||
                !string.IsNullOrEmpty(active.path) ||
                (active.isDirty && !Application.isBatchMode) ||
                active.rootCount != 0)
            {
                return;
            }

            m_TemporaryAnchorPath =
                "Assets/Developer/Verification/Integration/Generated/Lighting/APV-Test-Anchor-" +
                System.Guid.NewGuid().ToString("N") + ".unity";
            if (!EditorSceneManager.SaveScene(active, m_TemporaryAnchorPath))
                throw new System.InvalidOperationException(
                    "Could not create the temporary APV EditMode Scene anchor.");
        }

        [OneTimeTearDown]
        public void RestoreSceneAnchor()
        {
            if (string.IsNullOrEmpty(m_TemporaryAnchorPath))
                return;
            EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(m_TemporaryAnchorPath);
            m_TemporaryAnchorPath = null;
        }

        [SetUp]
        public void SetUp()
        {
            m_PreviousActiveScene = SceneManager.GetActiveScene();
        }

        [TearDown]
        public void TearDown()
        {
            if (m_PreviousActiveScene.IsValid() && m_PreviousActiveScene.isLoaded)
            {
                SceneManager.SetActiveScene(m_PreviousActiveScene);
            }

            for (int index = m_TestScenes.Count - 1; index >= 0; index--)
            {
                Scene scene = m_TestScenes[index];
                if (scene.IsValid() && scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
            m_TestScenes.Clear();
            foreach (string path in m_TestScenePaths)
                AssetDatabase.DeleteAsset(path);
            m_TestScenePaths.Clear();
        }

        [Test]
        public void Contract_WorldOrigin_ReturnsZeroOffset()
        {
            bool valid = OmniAdaptiveProbeVolumeSpaceContract.TryEvaluate(
                Matrix4x4.identity,
                false,
                Matrix4x4.identity,
                1,
                out Vector3 offset,
                out string reason);

            Assert.That(valid, Is.True, reason);
            Assert.That(offset, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void Contract_TranslatedDisplayRoot_ReturnsDisplayMinusBakedOffset()
        {
            Matrix4x4 display = Matrix4x4.Translate(new Vector3(74f, 364f, -2419f));

            bool valid = OmniAdaptiveProbeVolumeSpaceContract.TryEvaluate(
                display,
                false,
                Matrix4x4.identity,
                1,
                out Vector3 offset,
                out string reason);

            Assert.That(valid, Is.True, reason);
            Assert.That(offset, Is.EqualTo(new Vector3(74f, 364f, -2419f)));
        }

        [Test]
        public void Contract_ExplicitBakedRoot_ReturnsTranslationDifference()
        {
            Matrix4x4 display = Matrix4x4.TRS(
                new Vector3(10f, 20f, 30f), Quaternion.Euler(0f, 25f, 0f), Vector3.one);
            Matrix4x4 baked = Matrix4x4.TRS(
                new Vector3(-4f, 3f, 8f), Quaternion.Euler(0f, 25f, 0f), Vector3.one);

            bool valid = OmniAdaptiveProbeVolumeSpaceContract.TryEvaluate(
                display,
                true,
                baked,
                1,
                out Vector3 offset,
                out string reason);

            Assert.That(valid, Is.True, reason);
            Assert.That(offset, Is.EqualTo(new Vector3(14f, 17f, 22f)));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void Contract_RotationOrScaleDifference_IsRejected(
            bool rotateDisplay,
            bool scaleDisplay)
        {
            Quaternion rotation = rotateDisplay ? Quaternion.Euler(0f, 1f, 0f) : Quaternion.identity;
            Vector3 scale = scaleDisplay ? new Vector3(1.01f, 1f, 1f) : Vector3.one;
            Matrix4x4 display = Matrix4x4.TRS(Vector3.zero, rotation, scale);

            bool valid = OmniAdaptiveProbeVolumeSpaceContract.TryEvaluate(
                display,
                false,
                Matrix4x4.identity,
                1,
                out Vector3 _,
                out string reason);

            Assert.That(valid, Is.False);
            Assert.That(reason, Does.Contain("basis"));
        }

        [Test]
        public void Contract_MultipleActiveMappings_IsRejected()
        {
            bool valid = OmniAdaptiveProbeVolumeSpaceContract.TryEvaluate(
                Matrix4x4.identity,
                false,
                Matrix4x4.identity,
                2,
                out Vector3 _,
                out string reason);

            Assert.That(valid, Is.False);
            Assert.That(reason, Does.Contain("multiple"));
        }

        [Test]
        public void Contract_NonFiniteTranslation_IsRejected()
        {
            Matrix4x4 display = Matrix4x4.Translate(
                new Vector3(float.PositiveInfinity, 0f, 0f));

            bool valid = OmniAdaptiveProbeVolumeSpaceContract.TryEvaluate(
                display,
                false,
                Matrix4x4.identity,
                1,
                out Vector3 _,
                out string reason);

            Assert.That(valid, Is.False);
            Assert.That(reason, Is.Not.Empty);
        }

        [Test]
        public void Component_RuntimeCloneLeavesSharedProfileUnchanged()
        {
            RequireNoOtherActiveMapping();
            var root = new GameObject("APV display root");
            VolumeProfile sharedProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            ProbeVolumesOptions sharedOptions = sharedProfile.Add<ProbeVolumesOptions>(false);
            sharedOptions.worldOffset.overrideState = true;
            sharedOptions.worldOffset.value = new Vector3(9f, 8f, 7f);
            try
            {
                Volume volume = root.AddComponent<Volume>();
                ConfigureDedicatedVolume(volume);
                volume.sharedProfile = sharedProfile;
                root.transform.position = new Vector3(74f, 364f, -2419f);

                OmniAdaptiveProbeVolumeSpace mapping =
                    root.AddComponent<OmniAdaptiveProbeVolumeSpace>();

                Assert.That(mapping.TryRefreshNow(out string reason), Is.True, reason);
                Assert.That(volume.HasInstantiatedProfile(), Is.True);
                Assert.That(volume.profile, Is.Not.SameAs(sharedProfile));
                Assert.That(
                    volume.profile.TryGet(out ProbeVolumesOptions runtimeOptions),
                    Is.True);
                Assert.That(runtimeOptions.worldOffset.overrideState, Is.True);
                Assert.That(runtimeOptions.worldOffset.value, Is.EqualTo(root.transform.position));
                Assert.That(sharedOptions.worldOffset.overrideState, Is.True);
                Assert.That(sharedOptions.worldOffset.value, Is.EqualTo(new Vector3(9f, 8f, 7f)));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(sharedOptions);
                Object.DestroyImmediate(sharedProfile);
            }
        }

        [Test]
        public void Component_TransformChangeRefreshesOffsetSynchronously()
        {
            RequireNoOtherActiveMapping();
            var root = new GameObject("APV display root");
            try
            {
                OmniAdaptiveProbeVolumeSpace mapping =
                    root.AddComponent<OmniAdaptiveProbeVolumeSpace>();
                ConfigureDedicatedVolume(root.GetComponent<Volume>());
                root.transform.position = new Vector3(1f, 2f, 3f);

                Assert.That(mapping.TryRefreshNow(out string firstReason), Is.True, firstReason);
                Assert.That(mapping.CurrentWorldOffset, Is.EqualTo(new Vector3(1f, 2f, 3f)));

                root.transform.position = new Vector3(-10f, 6f, 12f);

                Assert.That(mapping.TryRefreshNow(out string secondReason), Is.True, secondReason);
                Assert.That(mapping.CurrentWorldOffset, Is.EqualTo(new Vector3(-10f, 6f, 12f)));
                Assert.That(mapping.IsApplied, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Component_InvalidBasisDisablesWorldOffsetOverride()
        {
            RequireNoOtherActiveMapping();
            var root = new GameObject("APV display root");
            try
            {
                OmniAdaptiveProbeVolumeSpace mapping =
                    root.AddComponent<OmniAdaptiveProbeVolumeSpace>();
                ConfigureDedicatedVolume(root.GetComponent<Volume>());
                Assert.That(mapping.TryRefreshNow(out string initialReason), Is.True, initialReason);

                root.transform.rotation = Quaternion.Euler(0f, 1f, 0f);

                Assert.That(mapping.TryRefreshNow(out string reason), Is.False);
                Assert.That(reason, Does.Contain("basis"));
                Volume volume = root.GetComponent<Volume>();
                Assert.That(volume.profile.TryGet(out ProbeVolumesOptions options), Is.True);
                Assert.That(options.worldOffset.overrideState, Is.False);
                Assert.That(mapping.IsApplied, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Requirement_AddsMappingAndStoresExpectedBakedRoot()
        {
            RequireNoOtherActiveMapping();
            var displayRoot = new GameObject("APV display root");
            var bakedRoot = new GameObject("APV baked root");
            try
            {
                OmniAdaptiveProbeVolumeSpaceRequirement requirement =
                    displayRoot.AddComponent<OmniAdaptiveProbeVolumeSpaceRequirement>();
                requirement.Configure(bakedRoot.transform);

                Assert.That(
                    displayRoot.GetComponent<OmniAdaptiveProbeVolumeSpace>(),
                    Is.Not.Null);
                Assert.That(requirement.ExpectedBakedSpaceRoot, Is.SameAs(bakedRoot.transform));
            }
            finally
            {
                Object.DestroyImmediate(displayRoot);
                Object.DestroyImmediate(bakedRoot);
            }
        }

        /// <summary>共通表示RootにLegacyとAPVの契約を1組ずつ置き、再実行でも増殖させません。</summary>
        [Test]
        public void Authoring_TranslatedRoot_ConfiguresCoexistingProbeContractsOnce()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject root = CreateRoot(scene, "Moved Probe Fixture");
            root.transform.position = new Vector3(74f, 364f, -2419f);

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                    root, null, false, out bool firstChanged, out string firstReason),
                Is.True,
                firstReason);
            Assert.That(firstChanged, Is.True);

            OmniLightProbeSpace legacySpace = root.GetComponent<OmniLightProbeSpace>();
            OmniLightProbeSpaceRequirement legacyRequirement =
                root.GetComponent<OmniLightProbeSpaceRequirement>();
            OmniAdaptiveProbeVolumeSpace apvSpace =
                root.GetComponent<OmniAdaptiveProbeVolumeSpace>();
            OmniAdaptiveProbeVolumeSpaceRequirement apvRequirement =
                root.GetComponent<OmniAdaptiveProbeVolumeSpaceRequirement>();
            Volume volume = root.GetComponent<Volume>();

            Assert.That(legacySpace, Is.Not.Null);
            Assert.That(legacyRequirement, Is.Not.Null);
            Assert.That(apvSpace, Is.Not.Null);
            Assert.That(apvRequirement, Is.Not.Null);
            Assert.That(legacySpace.BakedSpaceRoot, Is.Null);
            Assert.That(legacyRequirement.ExpectedBakedSpaceRoot, Is.Null);
            Assert.That(apvRequirement.ExpectedBakedSpaceRoot, Is.Null);
            Assert.That(volume.enabled && volume.isGlobal, Is.True);
            Assert.That(volume.weight, Is.EqualTo(1f));
            Assert.That(volume.blendDistance, Is.EqualTo(0f));
            Assert.That(volume.priority,
                Is.EqualTo(OmniAdaptiveProbeVolumeSpaceAuthoring.WorldOffsetVolumePriority));
            Assert.That(apvSpace.CurrentWorldOffset, Is.EqualTo(root.transform.position));
            Vector3 displaySample = root.transform.position + new Vector3(0.25f, 0.5f, -0.75f);
            Assert.That(
                legacySpace.TryToBakedPosition(displaySample, out Vector3 legacySample),
                Is.True);
            Assert.That(legacySample, Is.EqualTo(displaySample - apvSpace.CurrentWorldOffset));
            Assert.That(
                OmniAdaptiveProbeVolumeSpaceBuildGuard.TryValidateContracts(
                    scene, out string buildReason),
                Is.True,
                buildReason);

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                    root, null, false, out bool secondChanged, out string secondReason),
                Is.True,
                secondReason);
            Assert.That(secondChanged, Is.False);
            Assert.That(root.GetComponents<OmniLightProbeSpaceRequirement>(), Has.Length.EqualTo(1));
            Assert.That(root.GetComponents<OmniAdaptiveProbeVolumeSpaceRequirement>(),
                Has.Length.EqualTo(1));
            Assert.That(root.GetComponents<Volume>(), Has.Length.EqualTo(1));
        }

        /// <summary>公式worldOffsetで表せない回転はComponent追加前に拒否します。</summary>
        [Test]
        public void Authoring_RotatedRoot_RejectsWithoutAddingComponents()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject root = CreateRoot(scene, "Rotated Probe Fixture");
            root.transform.rotation = Quaternion.Euler(0f, 3f, 0f);
            int originalComponentCount = root.GetComponents<Component>().Length;

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                    root, null, false, out bool changed, out string reason),
                Is.False);
            Assert.That(changed, Is.False);
            Assert.That(reason, Does.Contain("平行移動"));
            Assert.That(root.GetComponents<Component>(), Has.Length.EqualTo(originalComponentCount));
        }

        [Test]
        public void Authoring_InactiveRoot_RejectsBeforeLightProbeMutation()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject root = CreateRoot(scene, "Inactive Probe Fixture");
            root.SetActive(false);

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                    root, null, false, out bool changed, out string reason),
                Is.False);
            Assert.That(changed, Is.False);
            Assert.That(reason, Does.Contain("非アクティブ"));
            Assert.That(root.GetComponents<Component>(), Has.Length.EqualTo(1));
        }

        [Test]
        public void Authoring_NearlySingularMatchingRoots_RejectsBeforeLightProbeMutation()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject display = CreateRoot(scene, "Tiny Display Root");
            GameObject baked = CreateRoot(scene, "Tiny Baked Root");
            display.transform.localScale = Vector3.one * 1.0e-5f;
            baked.transform.localScale = Vector3.one * 1.0e-5f;

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                    display, baked.transform, false,
                    out bool changed, out string reason),
                Is.False);
            Assert.That(changed, Is.False);
            Assert.That(reason, Does.Contain("singular"));
            Assert.That(display.GetComponents<Component>(), Has.Length.EqualTo(1));
        }

        [Test]
        public void Authoring_SecondActiveMapping_RejectsWithoutAddingComponents()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            CreateContractedRoot(scene);
            GameObject second = CreateRoot(scene, "Second Mapping");
            int originalComponentCount = second.GetComponents<Component>().Length;

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                    second, null, false, out bool changed, out string reason),
                Is.False);
            Assert.That(changed, Is.False);
            Assert.That(reason, Does.Contain("Camera"));
            Assert.That(second.GetComponents<Component>(),
                Has.Length.EqualTo(originalComponentCount));
        }

        /// <summary>
        /// Legacy契約の通知中に別のAPV空間が有効化されても、失敗後は既存契約と
        /// 専用Volumeを呼出し前の値へ戻します。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void Authoring_LateMappingConflict_RestoresExistingContractsAndVolume(
            bool recordUndo)
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject root = CreateRoot(scene, "Existing Probe Fixture");
            GameObject oldBaked = CreateRoot(scene, "Old Baked Root");
            GameObject newBaked = CreateRoot(scene, "New Baked Root");
            newBaked.transform.position = new Vector3(2f, 0f, 0f);

            OmniLightProbeSpace legacySpace =
                root.AddComponent<OmniLightProbeSpace>();
            OmniLightProbeSpaceRequirement legacyRequirement =
                root.AddComponent<OmniLightProbeSpaceRequirement>();
            legacySpace.Configure(oldBaked.transform);
            legacyRequirement.Configure(oldBaked.transform);

            OmniAdaptiveProbeVolumeSpaceRequirement apvRequirement =
                root.AddComponent<OmniAdaptiveProbeVolumeSpaceRequirement>();
            apvRequirement.Configure(oldBaked.transform);
            OmniAdaptiveProbeVolumeSpace apvSpace =
                root.GetComponent<OmniAdaptiveProbeVolumeSpace>();
            apvSpace.enabled = false;
            Volume volume = root.GetComponent<Volume>();
            volume.enabled = false;
            volume.isGlobal = false;
            volume.priority = 9f;
            volume.weight = 0.5f;
            volume.blendDistance = 3f;

            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            ProbeVolumesOptions options = profile.Add<ProbeVolumesOptions>(true);
            options.worldOffset.overrideState = true;
            options.worldOffset.value = new Vector3(4f, 5f, 6f);
            volume.profile = profile;

            GameObject otherRoot = CreateRoot(scene, "Concurrent APV Mapping");
            OmniAdaptiveProbeVolumeSpace otherSpace =
                otherRoot.AddComponent<OmniAdaptiveProbeVolumeSpace>();
            otherSpace.enabled = false;
            System.Action enableOtherMapping = () =>
            {
                if (legacySpace != null &&
                    legacySpace.BakedSpaceRoot == newBaked.transform)
                {
                    otherSpace.enabled = true;
                }
            };
            OmniLightProbeSpace.LightProbeSpaceChanged += enableOtherMapping;
            try
            {
                Assert.That(
                    OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                        root, newBaked.transform, recordUndo,
                        out bool changed, out string reason),
                    Is.False);
                Assert.That(changed, Is.False);
                Assert.That(reason, Does.Contain("multiple"));
                Assert.That(otherSpace.isActiveAndEnabled, Is.True);
                Assert.That(root.GetComponent<OmniLightProbeSpace>(),
                    Is.SameAs(legacySpace));
                Assert.That(root.GetComponent<OmniLightProbeSpaceRequirement>(),
                    Is.SameAs(legacyRequirement));
                Assert.That(root.GetComponent<OmniAdaptiveProbeVolumeSpace>(),
                    Is.SameAs(apvSpace));
                Assert.That(root.GetComponent<OmniAdaptiveProbeVolumeSpaceRequirement>(),
                    Is.SameAs(apvRequirement));
                Assert.That(root.GetComponent<Volume>(), Is.SameAs(volume));
                Assert.That(legacySpace.BakedSpaceRoot, Is.SameAs(oldBaked.transform));
                Assert.That(legacyRequirement.ExpectedBakedSpaceRoot,
                    Is.SameAs(oldBaked.transform));
                Assert.That(apvRequirement.ExpectedBakedSpaceRoot,
                    Is.SameAs(oldBaked.transform));
                Assert.That(apvSpace.enabled, Is.False);
                Assert.That(volume.enabled, Is.False);
                Assert.That(volume.isGlobal, Is.False);
                Assert.That(volume.priority, Is.EqualTo(9f));
                Assert.That(volume.weight, Is.EqualTo(0.5f));
                Assert.That(volume.blendDistance, Is.EqualTo(3f));
                Assert.That(volume.profile, Is.SameAs(profile));
                Assert.That(options.worldOffset.overrideState, Is.True);
                Assert.That(options.worldOffset.value,
                    Is.EqualTo(new Vector3(4f, 5f, 6f)));
            }
            finally
            {
                OmniLightProbeSpace.LightProbeSpaceChanged -= enableOtherMapping;
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        /// 後段で失敗した場合、RequireComponentが連鎖追加したAPVとVolumeも残しません。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void Authoring_LateMappingConflict_RemovesNewComponents(
            bool recordUndo)
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject root = CreateRoot(scene, "Legacy Only Fixture");
            GameObject oldBaked = CreateRoot(scene, "Old Baked Root");
            GameObject newBaked = CreateRoot(scene, "New Baked Root");
            newBaked.transform.position = new Vector3(2f, 0f, 0f);
            OmniLightProbeSpace legacySpace =
                root.AddComponent<OmniLightProbeSpace>();
            OmniLightProbeSpaceRequirement legacyRequirement =
                root.AddComponent<OmniLightProbeSpaceRequirement>();
            legacySpace.Configure(oldBaked.transform);
            legacyRequirement.Configure(oldBaked.transform);
            int initialComponentCount = root.GetComponents<Component>().Length;

            GameObject otherRoot = CreateRoot(scene, "Concurrent APV Mapping");
            OmniAdaptiveProbeVolumeSpace otherSpace =
                otherRoot.AddComponent<OmniAdaptiveProbeVolumeSpace>();
            otherSpace.enabled = false;
            System.Action enableOtherMapping = () =>
            {
                if (legacySpace != null &&
                    legacySpace.BakedSpaceRoot == newBaked.transform)
                {
                    otherSpace.enabled = true;
                }
            };
            OmniLightProbeSpace.LightProbeSpaceChanged += enableOtherMapping;
            try
            {
                Assert.That(
                    OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                        root, newBaked.transform, recordUndo,
                        out bool changed, out string reason),
                    Is.False);
                Assert.That(changed, Is.False);
                Assert.That(reason, Does.Contain("multiple"));
                Assert.That(root.GetComponents<Component>(),
                    Has.Length.EqualTo(initialComponentCount));
                Assert.That(root.GetComponent<OmniAdaptiveProbeVolumeSpace>(), Is.Null);
                Assert.That(root.GetComponent<OmniAdaptiveProbeVolumeSpaceRequirement>(),
                    Is.Null);
                Assert.That(root.GetComponent<Volume>(), Is.Null);
                Assert.That(legacySpace.BakedSpaceRoot, Is.SameAs(oldBaked.transform));
                Assert.That(legacyRequirement.ExpectedBakedSpaceRoot,
                    Is.SameAs(oldBaked.transform));
            }
            finally
            {
                OmniLightProbeSpace.LightProbeSpaceChanged -= enableOtherMapping;
            }
        }

        /// <summary>Legacy通知先が失敗しても更新済みbaked rootを残しません。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void Authoring_LightProbeListenerFailure_RestoresLegacyContract(
            bool recordUndo)
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject root = CreateRoot(scene, "Legacy Probe Fixture");
            GameObject oldBaked = CreateRoot(scene, "Old Baked Root");
            GameObject newBaked = CreateRoot(scene, "New Baked Root");
            newBaked.transform.position = new Vector3(2f, 0f, 0f);
            OmniLightProbeSpace legacySpace =
                root.AddComponent<OmniLightProbeSpace>();
            OmniLightProbeSpaceRequirement legacyRequirement =
                root.AddComponent<OmniLightProbeSpaceRequirement>();
            legacySpace.Configure(oldBaked.transform);
            legacyRequirement.Configure(oldBaked.transform);
            int initialComponentCount = root.GetComponents<Component>().Length;
            System.Action failingListener = () =>
            {
                if (legacySpace != null &&
                    legacySpace.BakedSpaceRoot == newBaked.transform)
                {
                    throw new System.InvalidOperationException(
                        "Injected Light Probe listener failure");
                }
            };
            OmniLightProbeSpace.LightProbeSpaceChanged += failingListener;
            try
            {
                Assert.That(
                    OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                        root, newBaked.transform, recordUndo,
                        out bool changed, out string reason),
                    Is.False);
                Assert.That(changed, Is.False);
                Assert.That(reason,
                    Does.Contain("Injected Light Probe listener failure"));
                Assert.That(root.GetComponents<Component>(),
                    Has.Length.EqualTo(initialComponentCount));
                Assert.That(legacySpace.BakedSpaceRoot, Is.SameAs(oldBaked.transform));
                Assert.That(legacyRequirement.ExpectedBakedSpaceRoot,
                    Is.SameAs(oldBaked.transform));
            }
            finally
            {
                OmniLightProbeSpace.LightProbeSpaceChanged -= failingListener;
            }
        }

        [Test]
        public void BuildGuard_WithoutRequirement_DoesNotCreateMapping()
        {
            Scene scene = CreateTestScene();
            GameObject root = CreateRoot(scene, "Uncontracted Root");

            Assert.DoesNotThrow(
                () => OmniAdaptiveProbeVolumeSpaceBuildGuard.ValidateOrThrowForTests(scene));
            Assert.That(root.GetComponent<OmniAdaptiveProbeVolumeSpace>(), Is.Null);
            Assert.That(root.GetComponent<OmniLightProbeSpace>(), Is.Null);
        }

        [Test]
        public void BuildGuard_NullBuildReport_DoesNotRejectInvalidContract()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject root = CreateContractedRoot(scene);
            root.GetComponent<Volume>().priority = 0f;
            Assert.That(
                OmniAdaptiveProbeVolumeSpaceBuildGuard.TryValidateContracts(
                    scene, out string _),
                Is.False);

            Assert.DoesNotThrow(
                () => new OmniAdaptiveProbeVolumeSpaceBuildGuard()
                    .OnProcessScene(scene, null));
        }

        [Test]
        public void BuildGuard_MismatchedBakedRoot_IsRejected()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject root = CreateContractedRoot(scene);
            GameObject otherRoot = CreateRoot(scene, "Other Baked Root");
            root.GetComponent<OmniLightProbeSpace>().Configure(otherRoot.transform);

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceBuildGuard.TryValidateContracts(
                    scene, out string reason),
                Is.False);
            Assert.That(reason, Does.Contain("ExpectedBakedSpaceRoot"));
            Assert.Throws<BuildFailedException>(
                () => OmniAdaptiveProbeVolumeSpaceBuildGuard.ValidateOrThrowForTests(scene));
        }

        [Test]
        public void BuildGuard_ForeignBakedRoot_IsRejected()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            Scene foreignScene = CreateTestScene();
            GameObject root = CreateContractedRoot(scene);
            GameObject foreignRoot = CreateRoot(foreignScene, "Foreign Baked Root");
            root.GetComponent<OmniLightProbeSpace>().Configure(foreignRoot.transform);
            root.GetComponent<OmniLightProbeSpaceRequirement>()
                .Configure(foreignRoot.transform);
            root.GetComponent<OmniAdaptiveProbeVolumeSpaceRequirement>()
                .Configure(foreignRoot.transform);

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceBuildGuard.TryValidateContracts(
                    scene, out string reason),
                Is.False);
            Assert.That(reason, Does.Contain("same scene"));
        }

        [Test]
        public void BuildGuard_InvalidVolumeSettings_AreRejected()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject root = CreateContractedRoot(scene);
            root.GetComponent<Volume>().weight = 0.5f;

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceBuildGuard.TryValidateContracts(
                    scene, out string reason),
                Is.False);
            Assert.That(reason, Does.Contain("full-weight"));
        }

        [Test]
        public void BuildGuard_ChangedBasis_IsRejected()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            GameObject root = CreateContractedRoot(scene);
            root.transform.localScale = new Vector3(1.02f, 1f, 1f);

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceBuildGuard.TryValidateContracts(
                    scene, out string reason),
                Is.False);
            Assert.That(reason, Does.Contain("worldOffset"));
        }

        [Test]
        public void BuildGuard_MultipleActiveMappings_AreRejected()
        {
            RequireNoOtherActiveMapping();
            Scene scene = CreateTestScene();
            CreateContractedRoot(scene);
            GameObject second = CreateRoot(scene, "Second Mapping");
            second.AddComponent<OmniAdaptiveProbeVolumeSpace>();

            Assert.That(
                OmniAdaptiveProbeVolumeSpaceBuildGuard.TryValidateContracts(
                    scene, out string reason),
                Is.False);
            Assert.That(reason, Does.Contain("exactly one active"));
        }

        [Test]
        public void Component_SeparateLoadedScenes_RejectCameraGlobalConflict()
        {
            RequireNoOtherActiveMapping();
            Scene firstScene = CreateTestScene();
            Scene secondScene = CreateTestScene();
            GameObject firstRoot = CreateRoot(firstScene, "First Mapping");
            GameObject secondRoot = CreateRoot(secondScene, "Second Mapping");
            OmniAdaptiveProbeVolumeSpace first =
                firstRoot.AddComponent<OmniAdaptiveProbeVolumeSpace>();
            OmniAdaptiveProbeVolumeSpace second =
                secondRoot.AddComponent<OmniAdaptiveProbeVolumeSpace>();

            Assert.That(first.TryEvaluate(out Vector3 _, out string firstReason), Is.False);
            Assert.That(second.TryEvaluate(out Vector3 _, out string secondReason), Is.False);
            Assert.That(firstReason, Does.Contain("multiple"));
            Assert.That(secondReason, Does.Contain("multiple"));
        }

        [Test]
        public void BuildGuard_OtherLoadedScene_DoesNotInvalidateSceneLocalContract()
        {
            RequireNoOtherActiveMapping();
            Scene firstScene = CreateTestScene();
            Scene secondScene = CreateTestScene();
            GameObject firstRoot = CreateContractedRoot(firstScene);
            GameObject secondRoot = CreateRoot(secondScene, "Unrelated Active APV Mapping");
            secondRoot.AddComponent<OmniAdaptiveProbeVolumeSpace>();

            Assert.That(
                firstRoot.GetComponent<OmniAdaptiveProbeVolumeSpace>()
                    .TryEvaluate(out _, out string runtimeReason),
                Is.False);
            Assert.That(runtimeReason, Does.Contain("multiple"));
            Assert.That(
                OmniAdaptiveProbeVolumeSpaceBuildGuard.TryValidateContracts(
                    firstScene, out string buildReason),
                Is.True,
                buildReason);
        }

        /// <summary>有限な行列の原点差だけがoverflowしても、APVへ非有限offsetを適用しません。</summary>
        [Test]
        public void Contract_FiniteOriginsWithOverflowingDifference_AreRejected()
        {
            Matrix4x4 display = Matrix4x4.Translate(new Vector3(float.MaxValue, 0f, 0f));
            Matrix4x4 baked = Matrix4x4.Translate(new Vector3(-float.MaxValue, 0f, 0f));

            bool valid = OmniAdaptiveProbeVolumeSpaceContract.TryEvaluate(
                display, true, baked, 1, out Vector3 _, out string reason);

            Assert.That(valid, Is.False);
            Assert.That(reason, Does.Contain("worldOffset"));
            Assert.That(reason, Does.Contain("non-finite"));
        }

        /// <summary>適用済みVolumeが不正になったらoverrideを外し、修復後は新offsetを再適用します。</summary>
        [Test]
        public void Component_InvalidVolumeClearsOverrideAndRecoversWithoutChangingSharedProfile()
        {
            RequireNoOtherActiveMapping();
            var root = new GameObject("APV Volume recovery root");
            VolumeProfile sharedProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            ProbeVolumesOptions sharedOptions = sharedProfile.Add<ProbeVolumesOptions>(false);
            sharedOptions.worldOffset.overrideState = true;
            sharedOptions.worldOffset.value = new Vector3(9f, 8f, 7f);
            VolumeProfile runtimeProfile = null;
            ProbeVolumesOptions runtimeOptions = null;
            try
            {
                Volume volume = root.AddComponent<Volume>();
                ConfigureDedicatedVolume(volume);
                volume.sharedProfile = sharedProfile;
                root.transform.position = new Vector3(3f, 4f, 5f);
                OmniAdaptiveProbeVolumeSpace mapping =
                    root.AddComponent<OmniAdaptiveProbeVolumeSpace>();

                Assert.That(mapping.TryRefreshNow(out string initialReason), Is.True, initialReason);
                runtimeProfile = volume.profile;
                Assert.That(runtimeProfile, Is.Not.SameAs(sharedProfile));
                Assert.That(runtimeProfile.TryGet(out runtimeOptions), Is.True);
                Assert.That(runtimeOptions.worldOffset.overrideState, Is.True);
                Assert.That(runtimeOptions.worldOffset.value, Is.EqualTo(new Vector3(3f, 4f, 5f)));

                volume.weight = 0.5f;
                Assert.That(mapping.TryRefreshNow(out string invalidReason), Is.False);
                Assert.That(invalidReason, Does.Contain("full-weight"));
                Assert.That(mapping.IsApplied, Is.False);
                Assert.That(mapping.CurrentWorldOffset, Is.EqualTo(Vector3.zero));
                Assert.That(runtimeOptions.worldOffset.overrideState, Is.False);
                Assert.That(volume.profile, Is.SameAs(runtimeProfile));
                Assert.That(sharedOptions.worldOffset.overrideState, Is.True);
                Assert.That(sharedOptions.worldOffset.value, Is.EqualTo(new Vector3(9f, 8f, 7f)));

                root.transform.position = new Vector3(-8f, 2f, 6f);
                volume.weight = 1f;
                Assert.That(mapping.TryRefreshNow(out string recoveredReason), Is.True, recoveredReason);
                Assert.That(mapping.IsApplied, Is.True);
                Assert.That(mapping.CurrentWorldOffset, Is.EqualTo(new Vector3(-8f, 2f, 6f)));
                Assert.That(runtimeOptions.worldOffset.overrideState, Is.True);
                Assert.That(runtimeOptions.worldOffset.value, Is.EqualTo(new Vector3(-8f, 2f, 6f)));
                Assert.That(volume.profile, Is.SameAs(runtimeProfile));
                Assert.That(volume.sharedProfile, Is.SameAs(sharedProfile));
                Assert.That(sharedOptions.worldOffset.overrideState, Is.True);
                Assert.That(sharedOptions.worldOffset.value, Is.EqualTo(new Vector3(9f, 8f, 7f)));
            }
            finally
            {
                Object.DestroyImmediate(root);
                if (runtimeOptions != null)
                    Object.DestroyImmediate(runtimeOptions);
                if (runtimeProfile != null)
                    Object.DestroyImmediate(runtimeProfile);
                Object.DestroyImmediate(sharedOptions);
                Object.DestroyImmediate(sharedProfile);
            }
        }

        private Scene CreateTestScene()
        {
            if (string.IsNullOrEmpty(m_PreviousActiveScene.path))
            {
                Assert.Ignore(
                    "APV Scene integration tests preserve an unsaved active user Scene.");
            }
            SceneManager.SetActiveScene(m_PreviousActiveScene);
            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            string path =
                "Assets/Developer/Verification/Integration/Generated/Lighting/APV-Test-Scene-" +
                System.Guid.NewGuid().ToString("N") + ".unity";
            if (!EditorSceneManager.SaveScene(scene, path))
                throw new System.InvalidOperationException(
                    "Could not save a temporary APV EditMode Scene.");
            m_TestScenes.Add(scene);
            m_TestScenePaths.Add(path);
            return scene;
        }

        private static GameObject CreateRoot(Scene scene, string name)
        {
            var root = new GameObject(name);
            SceneManager.MoveGameObjectToScene(root, scene);
            return root;
        }

        private static GameObject CreateContractedRoot(Scene scene)
        {
            GameObject root = CreateRoot(scene, "Contracted APV Root");
            Assert.That(
                OmniAdaptiveProbeVolumeSpaceAuthoring.TryEnsureContract(
                    root, null, false, out bool changed, out string reason),
                Is.True,
                reason);
            Assert.That(changed, Is.True);
            return root;
        }

        private static void RequireNoOtherActiveMapping()
        {
            int count = 0;
            foreach (OmniAdaptiveProbeVolumeSpace space in
                     Resources.FindObjectsOfTypeAll<OmniAdaptiveProbeVolumeSpace>())
            {
                if (space == null || !space.isActiveAndEnabled)
                {
                    continue;
                }

                Scene scene = space.gameObject.scene;
                if (scene.IsValid() && scene.isLoaded)
                {
                    count++;
                }
            }

            Assume.That(
                count,
                Is.Zero,
                "APV component integration tests require an isolated loaded Scene.");
        }

        private static void ConfigureDedicatedVolume(Volume volume)
        {
            volume.isGlobal = true;
            volume.priority = OmniAdaptiveProbeVolumeSpace.DedicatedVolumePriority;
            volume.weight = 1f;
            volume.blendDistance = 0f;
        }
    }
}
