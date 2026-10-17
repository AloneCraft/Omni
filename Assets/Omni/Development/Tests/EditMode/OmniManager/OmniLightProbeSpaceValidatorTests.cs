using System.Collections.Generic;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radial Scene BRGがLight Probeを照会する有限空間の診断、確認付き修復、
    /// Player Build契約を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniLightProbeSpaceValidatorTests
    {
        private readonly List<Scene> m_Scenes = new();
        private readonly List<Scene> m_PreviewScenes = new();
        private readonly List<string> m_TemporaryScenePaths = new();
        private readonly List<Material> m_Materials = new();
        private readonly List<Mesh> m_Meshes = new();
        private RadialSceneBatchBackendMode m_PreviousMode;
        private Scene m_PreviousActiveScene;
        private bool m_PreviousAutomaticCheckSuppression;
        private string m_TemporaryAnchorPath;
        private System.Func<MeshRenderer, int, Material, bool> m_PreviousUnmappedSceneMaterial;
        private bool m_UnmappedSceneMaterialSaved;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            Scene active = SceneManager.GetActiveScene();
            if (!active.IsValid() || !string.IsNullOrEmpty(active.path))
            {
                return;
            }

            // EditorのTest Runnerも未保存Sceneを用意するため、Additive前に専用anchorが必要です。
            // 既存の未保存作業を取り込まないよう、空または既定Camera/Lightだけのclean Sceneに限定します。
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
            Assert.That(active.isDirty, Is.False, "未保存の変更があるSceneを試験用に保存しません。");
            foreach (GameObject root in active.GetRootGameObjects())
            {
                bool defaultRoot =
                    (root.name == "Main Camera" && root.GetComponent<Camera>() != null) ||
                    (root.name == "Directional Light" && root.GetComponent<Light>() != null);
                Assert.That(defaultRoot && root.transform.childCount == 0 &&
                    root.GetComponentsInChildren<Renderer>(true).Length == 0, Is.True,
                    "Test Runnerの空または既定Sceneだけをanchorにできます。");
                foreach (Component component in root.GetComponents<Component>())
                {
                    Assert.That(component, Is.Not.Null);
                    string typeName = component.GetType().FullName;
                    bool defaultComponent = component is Transform ||
                        (root.name == "Main Camera" &&
                            (component is Camera || component is AudioListener ||
                             typeName == "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData")) ||
                        (root.name == "Directional Light" &&
                            (component is Light ||
                             typeName == "UnityEngine.Rendering.Universal.UniversalAdditionalLightData"));
                    Assert.That(defaultComponent, Is.True,
                        "追加Componentを持つSceneを試験用に保存しません: " + typeName);
                }
            }
            string anchorPath = "Assets/Omni/Development/Tests/Fixtures/" +
                $"OmniLightProbeSpaceValidatorAnchor-{System.Guid.NewGuid():N}.unity";
            if (!EditorSceneManager.SaveScene(
                    active,
                    anchorPath,
                    false))
            {
                throw new System.InvalidOperationException(
                    "Could not save the owned EditMode Scene anchor.");
            }
            m_TemporaryAnchorPath = anchorPath;
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            if (string.IsNullOrEmpty(m_TemporaryAnchorPath))
            {
                return;
            }

            Scene anchor = SceneManager.GetSceneByPath(m_TemporaryAnchorPath);
            if (anchor.IsValid() && anchor.isLoaded)
            {
                if (SceneManager.sceneCount == 1)
                {
                    Assert.That(SceneManager.GetActiveScene().path, Is.EqualTo(m_TemporaryAnchorPath));
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
                else
                {
                    Assert.That(EditorSceneManager.CloseScene(anchor, true), Is.True);
                }
            }
            Assert.That(AssetDatabase.DeleteAsset(m_TemporaryAnchorPath), Is.True);
            m_TemporaryAnchorPath = null;
        }

        [SetUp]
        public void SetUp()
        {
            // Editorは「永続資産でないMaterialはsidecarを作れない」として、そのRendererをScene BRGの候補から外す判定を
            // 登録します（RadialSceneBrgUnmappedMaterialRegistration、9a63e998）。Light Probe空間の診断も同じ判定で
            // そのRendererを対象外にします。このFixtureはメモリ上のMaterialを使い、確かめたいのは診断そのものなので、
            // 判定はテスト中だけ外します（RadialSceneBatchRendererServiceTestsと同じ扱い）。退避はSetUpの最初に行います。
            m_PreviousUnmappedSceneMaterial = ReadUnmappedSceneMaterialPredicate();
            m_UnmappedSceneMaterialSaved = true;
            RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial(null);

            m_PreviousActiveScene = SceneManager.GetActiveScene();
            m_PreviousMode = RadialBatchRendererRegistry.Mode;
            m_PreviousAutomaticCheckSuppression =
                OmniLightProbeSpaceNotificationMonitor.SuppressAutomaticChecksForTests;
            RadialBatchRendererRegistry.Mode =
                RadialSceneBatchBackendMode.BatchRendererGroup;
            OmniLightProbeSpaceNotificationMonitor.SuppressAutomaticChecksForTests = true;
            OmniLightProbeSpaceNotificationMonitor.ResetSessionStateForTests();
        }

        [TearDown]
        public void TearDown()
        {
            if (m_UnmappedSceneMaterialSaved)
            {
                RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial(
                    m_PreviousUnmappedSceneMaterial);
                m_PreviousUnmappedSceneMaterial = null;
                m_UnmappedSceneMaterialSaved = false;
            }

            OmniLightProbeSpaceNotificationMonitor.ResetSessionStateForTests();
            RadialBatchRendererRegistry.Mode = m_PreviousMode;

            for (int index = m_PreviewScenes.Count - 1; index >= 0; index--)
            {
                Scene previewScene = m_PreviewScenes[index];
                if (previewScene.IsValid())
                {
                    EditorSceneManager.ClosePreviewScene(previewScene);
                }
            }
            m_PreviewScenes.Clear();

            for (int index = m_Scenes.Count - 1; index >= 0; index--)
            {
                Scene scene = m_Scenes[index];
                if (scene.IsValid() && scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
            m_Scenes.Clear();
            foreach (string temporaryScenePath in m_TemporaryScenePaths)
            {
                AssetDatabase.DeleteAsset(temporaryScenePath);
            }
            m_TemporaryScenePaths.Clear();

            if (m_PreviousActiveScene.IsValid() && m_PreviousActiveScene.isLoaded)
            {
                SceneManager.SetActiveScene(m_PreviousActiveScene);
            }

            foreach (Material material in m_Materials)
            {
                if (material != null)
                {
                    Object.DestroyImmediate(material);
                }
            }
            m_Materials.Clear();
            foreach (Mesh mesh in m_Meshes)
            {
                if (mesh != null)
                {
                    Object.DestroyImmediate(mesh);
                }
            }
            m_Meshes.Clear();
            OmniLightProbeSpaceNotificationMonitor.ResetSessionStateForTests();
            OmniLightProbeSpaceNotificationMonitor.SuppressAutomaticChecksForTests =
                m_PreviousAutomaticCheckSuppression;
        }

        /// <summary>RendererとProbeが同じUnityワールド空間ならSpaceは不要です。</summary>
        [Test]
        public void AnalyzeScene_WorldSpaceSamplesInsideProbeBounds_IsValid()
        {
            Scene scene = CreateRadialScene();
            CreateRenderer(scene, null, Vector3.zero);

            OmniLightProbeSpaceValidationReport report = Analyze(
                scene,
                CreateProbeCube(Vector3.zero, 4.0f));

            Assert.That(report.Status, Is.EqualTo(OmniLightProbeSpaceStatus.Valid));
            Assert.That(report.AffectedRendererCount, Is.EqualTo(1));
        }

        /// <summary>移動Rootを原点焼成空間へ戻す候補が一意なら修復可能です。</summary>
        [Test]
        public void AnalyzeScene_TranslatedSingleRoot_IsMissingFixable()
        {
            Scene scene = CreateRadialScene();
            Transform root = CreateRoot(scene, "Translated Display Root", new Vector3(100.0f, 0.0f, 0.0f));
            CreateRenderer(scene, root, Vector3.zero);

            OmniLightProbeSpaceValidationReport report = Analyze(
                scene,
                CreateProbeCube(Vector3.zero, 4.0f));

            Assert.That(report.Status, Is.EqualTo(OmniLightProbeSpaceStatus.MissingFixable));
            Assert.That(report.CandidateRoot, Is.SameAs(root));
            Assert.That(report.AffectedRendererCount, Is.EqualTo(1));
            Assert.That(report.Fingerprint, Is.Not.Empty);
        }

        /// <summary>異なる表示Rootが必要な場合は推測で追加しません。</summary>
        [Test]
        public void AnalyzeScene_MultipleTranslatedRoots_IsMissingAmbiguous()
        {
            Scene scene = CreateRadialScene();
            Transform first = CreateRoot(scene, "First Display Root", new Vector3(100.0f, 0.0f, 0.0f));
            Transform second = CreateRoot(scene, "Second Display Root", new Vector3(200.0f, 0.0f, 0.0f));
            CreateRenderer(scene, first, Vector3.zero);
            CreateRenderer(scene, second, Vector3.zero);

            OmniLightProbeSpaceValidationReport report = Analyze(
                scene,
                CreateProbeCube(Vector3.zero, 4.0f));

            Assert.That(report.Status, Is.EqualTo(OmniLightProbeSpaceStatus.MissingAmbiguous));
            Assert.That(report.CandidateRoot, Is.Null);
            Assert.That(report.AffectedRendererCount, Is.EqualTo(2));
        }

        /// <summary>離れたProbe領域を1つのAABBとして誤認し、自動修復しません。</summary>
        [Test]
        public void AnalyzeScene_SeparatedProbeRegions_IsMissingAmbiguous()
        {
            Scene scene = CreateRadialScene();
            Transform root = CreateRoot(
                scene,
                "Translated Display Root",
                new Vector3(100.0f, 0.0f, 0.0f));
            CreateRenderer(scene, root, Vector3.zero);
            var probes = new List<Vector3>();
            probes.AddRange(CreateProbeCube(Vector3.zero, 4.0f));
            probes.AddRange(
                CreateProbeCube(new Vector3(1000.0f, 0.0f, 0.0f), 4.0f));

            OmniLightProbeSpaceValidationReport report = Analyze(scene, probes);

            Assert.That(
                report.Status,
                Is.EqualTo(OmniLightProbeSpaceStatus.MissingAmbiguous));
            StringAssert.Contains("複数の離れたLight Probe領域", report.Reason);
        }

        /// <summary>Probe未使用と明示anchorはSpace診断の対象外です。</summary>
        [Test]
        public void AnalyzeScene_OffAndExplicitAnchor_AreNotAffected()
        {
            Scene scene = CreateRadialScene();
            MeshRenderer off = CreateRenderer(scene, null, Vector3.zero);
            off.lightProbeUsage = LightProbeUsage.Off;
            MeshRenderer anchored = CreateRenderer(scene, null, Vector3.one);
            anchored.probeAnchor = CreateRoot(scene, "Probe Anchor", Vector3.one);

            OmniLightProbeSpaceValidationReport report = Analyze(
                scene,
                CreateProbeCube(Vector3.zero, 4.0f));

            Assert.That(report.Status, Is.EqualTo(OmniLightProbeSpaceStatus.NotApplicable));
            Assert.That(report.AffectedRendererCount, Is.Zero);
        }

        /// <summary>Probeデータが無ければ不足を推測しません。</summary>
        [Test]
        public void AnalyzeScene_NoProbeData_IsNotApplicable()
        {
            Scene scene = CreateRadialScene();
            CreateRenderer(scene, null, new Vector3(100.0f, 0.0f, 0.0f));

            OmniLightProbeSpaceValidationReport report = Analyze(
                scene,
                System.Array.Empty<Vector3>());

            Assert.That(report.Status, Is.EqualTo(OmniLightProbeSpaceStatus.NotApplicable));
        }

        /// <summary>RadialCameraを持たないStandard Sceneへ警告を持ち込みません。</summary>
        [Test]
        public void AnalyzeScene_WithoutRadialCamera_IsNotApplicable()
        {
            Scene scene = CreateScene();
            CreateRenderer(scene, null, new Vector3(100.0f, 0.0f, 0.0f));

            OmniLightProbeSpaceValidationReport report = Analyze(
                scene,
                CreateProbeCube(Vector3.zero, 4.0f));

            Assert.That(report.Status, Is.EqualTo(OmniLightProbeSpaceStatus.NotApplicable));
        }

        /// <summary>既存Spaceが有限の焼成位置を返す場合は修復不要です。</summary>
        [Test]
        public void AnalyzeScene_ExistingValidSpace_IsValid()
        {
            Scene scene = CreateRadialScene();
            Transform root = CreateRoot(
                scene,
                "Mapped Display Root",
                new Vector3(100.0f, 0.0f, 0.0f));
            root.gameObject.AddComponent<OmniLightProbeSpace>();
            CreateRenderer(scene, root, Vector3.zero);

            OmniLightProbeSpaceValidationReport report = Analyze(
                scene,
                CreateProbeCube(Vector3.zero, 4.0f));

            Assert.That(report.Status, Is.EqualTo(OmniLightProbeSpaceStatus.Valid));
            Assert.That(report.AffectedRendererCount, Is.EqualTo(1));
        }

        /// <summary>Preview SceneとDontSave階層は自動診断へ含めません。</summary>
        [Test]
        public void AnalyzeScene_PreviewAndDontSaveObjects_AreNotApplicable()
        {
            Scene preview = EditorSceneManager.NewPreviewScene();
            m_PreviewScenes.Add(preview);
            var previewCamera = new GameObject("Preview Radial Camera");
            SceneManager.MoveGameObjectToScene(previewCamera, preview);
            previewCamera.AddComponent<Camera>();
            previewCamera.AddComponent<RadialCamera>();
            CreateRenderer(preview, null, new Vector3(100.0f, 0.0f, 0.0f));
            Assert.That(
                Analyze(preview, CreateProbeCube(Vector3.zero, 4.0f)).Status,
                Is.EqualTo(OmniLightProbeSpaceStatus.NotApplicable));

            Scene regular = CreateRadialScene();
            MeshRenderer dontSave = CreateRenderer(
                regular,
                null,
                new Vector3(100.0f, 0.0f, 0.0f));
            dontSave.gameObject.hideFlags = HideFlags.DontSaveInEditor;
            Assert.That(
                Analyze(regular, CreateProbeCube(Vector3.zero, 4.0f)).Status,
                Is.EqualTo(OmniLightProbeSpaceStatus.NotApplicable));
        }

        /// <summary>Legacy backendでは推定警告を出しません。</summary>
        [Test]
        public void AnalyzeScene_LegacyBackend_IsNotApplicable()
        {
            Scene scene = CreateRadialScene();
            CreateRenderer(scene, null, new Vector3(100.0f, 0.0f, 0.0f));
            RadialBatchRendererRegistry.Mode = RadialSceneBatchBackendMode.Legacy;

            OmniLightProbeSpaceValidationReport report = Analyze(
                scene,
                CreateProbeCube(Vector3.zero, 4.0f));

            Assert.That(report.Status, Is.EqualTo(OmniLightProbeSpaceStatus.NotApplicable));
        }

        /// <summary>一意な候補だけをUndo可能な1操作で修復します。</summary>
        [Test]
        public void Repair_FixableReport_AddsContractAndSupportsUndoRedo()
        {
            Scene scene = CreateRadialScene();
            Transform root = CreateRoot(scene, "Repair Display Root", new Vector3(100.0f, 0.0f, 0.0f));
            CreateRenderer(scene, root, Vector3.zero);
            Vector3[] probes = CreateProbeCube(Vector3.zero, 4.0f);
            OmniLightProbeSpaceValidationReport report = Analyze(scene, probes);
            Assert.That(root.GetComponent<OmniLightProbeSpace>(), Is.Null);
            Assert.That(
                root.GetComponent<OmniLightProbeSpaceRequirement>(),
                Is.Null);

            int notifications = 0;
            void OnSpaceChanged() => notifications++;
            OmniLightProbeSpace.LightProbeSpaceChanged += OnSpaceChanged;
            try
            {
                Assert.That(
                    OmniLightProbeSpaceRepair.TryRepairForTests(
                        report,
                        probes,
                        out string reason),
                    Is.True,
                    reason);
            }
            finally
            {
                OmniLightProbeSpace.LightProbeSpaceChanged -= OnSpaceChanged;
            }

            Assert.That(notifications, Is.GreaterThanOrEqualTo(1));
            Assert.That(root.GetComponent<OmniLightProbeSpaceRequirement>(), Is.Not.Null);
            Assert.That(root.GetComponent<OmniLightProbeSpace>(), Is.Not.Null);
            Assert.That(root.GetComponent<OmniLightProbeSpace>().BakedSpaceRoot, Is.Null);
            Assert.That(
                root.GetComponent<OmniLightProbeSpaceRequirement>().ExpectedBakedSpaceRoot,
                Is.Null);
            Assert.That(scene.isDirty, Is.True);

            Undo.PerformUndo();
            Assert.That(root.GetComponent<OmniLightProbeSpaceRequirement>(), Is.Null);
            Assert.That(root.GetComponent<OmniLightProbeSpace>(), Is.Null);

            Undo.PerformRedo();
            Assert.That(root.GetComponent<OmniLightProbeSpaceRequirement>(), Is.Not.Null);
            Assert.That(root.GetComponent<OmniLightProbeSpace>(), Is.Not.Null);
        }

        /// <summary>診断後にRootが変わった場合は古いfingerprintでSceneを変更しません。</summary>
        [Test]
        public void Repair_StaleFingerprint_StopsWithoutMutation()
        {
            Scene scene = CreateRadialScene();
            Transform root = CreateRoot(
                scene,
                "Stale Display Root",
                new Vector3(100.0f, 0.0f, 0.0f));
            CreateRenderer(scene, root, Vector3.zero);
            Vector3[] probes = CreateProbeCube(Vector3.zero, 4.0f);
            OmniLightProbeSpaceValidationReport report = Analyze(scene, probes);

            root.position += Vector3.right;

            Assert.That(
                OmniLightProbeSpaceRepair.TryRepairForTests(
                    report,
                    probes,
                    out string reason),
                Is.False);
            StringAssert.Contains("変わりました", reason);
            Assert.That(root.GetComponent<OmniLightProbeSpace>(), Is.Null);
            Assert.That(
                root.GetComponent<OmniLightProbeSpaceRequirement>(),
                Is.Null);
        }

        /// <summary>キャンセル相当の抑止はセッション内だけで、手動再表示を妨げません。</summary>
        [Test]
        public void NotificationSuppression_ManualRedisplayRemainsAvailable()
        {
            const string fingerprint = "scene:fixable:123";

            Assert.That(
                OmniLightProbeSpaceNotificationMonitor.TryReserveAutomaticDisplayForTests(
                    fingerprint),
                Is.True);
            Assert.That(
                OmniLightProbeSpaceNotificationMonitor.TryReserveAutomaticDisplayForTests(
                    fingerprint),
                Is.False);
            Assert.That(
                OmniLightProbeSpaceNotificationMonitor.IsManualDisplayAllowedForTests(
                    fingerprint),
                Is.True);

            OmniLightProbeSpaceNotificationMonitor.ResetSessionStateForTests();
            Assert.That(
                OmniLightProbeSpaceNotificationMonitor.TryReserveAutomaticDisplayForTests(
                    fingerprint),
                Is.True);
        }

        /// <summary>ProbeのAABBが同じでも内部配置が変われば再通知できるfingerprintにします。</summary>
        [Test]
        public void Fingerprint_ProbeTopologyChangesInsideSameBounds_Changes()
        {
            Scene scene = CreateRadialScene();
            CreateRenderer(scene, null, Vector3.zero);
            var firstProbes = new List<Vector3>(CreateProbeCube(Vector3.zero, 4.0f))
            {
                Vector3.zero,
            };
            var secondProbes = new List<Vector3>(CreateProbeCube(Vector3.zero, 4.0f))
            {
                new Vector3(0.5f, 0.0f, 0.0f),
            };

            OmniLightProbeSpaceValidationReport first = Analyze(scene, firstProbes);
            OmniLightProbeSpaceValidationReport second = Analyze(scene, secondProbes);

            Assert.That(first.Status, Is.EqualTo(second.Status));
            Assert.That(first.ProbeBounds, Is.EqualTo(second.ProbeBounds));
            Assert.That(first.Fingerprint, Is.Not.EqualTo(second.Fingerprint));
        }

        /// <summary>Renderer集合とsample AABBが同じでも、各sampleの対応が変われば再通知します。</summary>
        [Test]
        public void Fingerprint_RendererSamplesChangeInsideSameBounds_Changes()
        {
            Scene scene = CreateRadialScene();
            MeshRenderer firstRenderer = CreateRenderer(
                scene,
                null,
                new Vector3(-1.0f, 0.0f, 0.0f));
            MeshRenderer secondRenderer = CreateRenderer(
                scene,
                null,
                new Vector3(1.0f, 0.0f, 0.0f));
            Vector3[] probes = CreateProbeCube(Vector3.zero, 4.0f);

            OmniLightProbeSpaceValidationReport first = Analyze(scene, probes);
            (firstRenderer.transform.position, secondRenderer.transform.position) =
                (secondRenderer.transform.position, firstRenderer.transform.position);
            OmniLightProbeSpaceValidationReport second = Analyze(scene, probes);

            Assert.That(first.Status, Is.EqualTo(second.Status));
            Assert.That(
                first.CurrentSampleBounds,
                Is.EqualTo(second.CurrentSampleBounds));
            Assert.That(first.Fingerprint, Is.Not.EqualTo(second.Fingerprint));
        }

        /// <summary>共通authoring APIは二重追加せず、非null baked rootも同期します。</summary>
        [Test]
        public void Authoring_RepeatedEnsure_SynchronizesWithoutDuplicateComponents()
        {
            Scene scene = CreateScene();
            Transform displayRoot = CreateRoot(scene, "Display Root", Vector3.zero);
            Transform bakedRoot = CreateRoot(scene, "Baked Root", new Vector3(5.0f, 0.0f, 0.0f));

            Assert.That(
                OmniLightProbeSpaceAuthoring.TryEnsureContract(
                    displayRoot.gameObject,
                    bakedRoot,
                    false,
                    out bool firstChanged,
                    out string firstReason),
                Is.True,
                firstReason);
            Assert.That(firstChanged, Is.True);
            Assert.That(
                OmniLightProbeSpaceAuthoring.TryEnsureContract(
                    displayRoot.gameObject,
                    bakedRoot,
                    false,
                    out bool secondChanged,
                    out string secondReason),
                Is.True,
                secondReason);

            Assert.That(secondChanged, Is.False);
            Assert.That(
                displayRoot.GetComponents<OmniLightProbeSpace>(),
                Has.Length.EqualTo(1));
            Assert.That(
                displayRoot.GetComponents<OmniLightProbeSpaceRequirement>(),
                Has.Length.EqualTo(1));
            Assert.That(
                displayRoot.GetComponent<OmniLightProbeSpace>().BakedSpaceRoot,
                Is.SameAs(bakedRoot));
            Assert.That(
                displayRoot.GetComponent<OmniLightProbeSpaceRequirement>()
                    .ExpectedBakedSpaceRoot,
                Is.SameAs(bakedRoot));
            Assert.That(
                OmniLightProbeSpaceBuildGuard.TryValidateContracts(
                    scene,
                    out string contractReason),
                Is.True,
                contractReason);
        }

        /// <summary>推定修復候補はOmniValidatorで非自動修復のScene Warningにします。</summary>
        [Test]
        public void OmniValidator_MissingFixable_AppendsSceneWarningWithInspectorGuidance()
        {
            Scene scene = CreateRadialScene();
            Transform root = CreateRoot(
                scene,
                "Validator Display Root",
                new Vector3(100.0f, 0.0f, 0.0f));
            CreateRenderer(scene, root, Vector3.zero);
            OmniLightProbeSpaceValidationReport report = Analyze(
                scene,
                CreateProbeCube(Vector3.zero, 4.0f));
            var issues = new List<OmniIssue>();

            OmniValidator.AppendLightProbeSpaceIssueForTests(issues, report);

            Assert.That(issues, Has.Count.EqualTo(1));
            Assert.That(issues[0].Severity, Is.EqualTo(IssueSeverity.Warning));
            Assert.That(issues[0].Category, Is.EqualTo(IssueCategory.Scene));
            Assert.That(issues[0].IsFixable, Is.False);
            // Editorの表示言語に依存しない語で、Inspectorへの案内であることを確かめます。
            Assert.That(
                issues[0].RecommendedFix,
                Does.Contain("Omni Light Probe Space").And.Contain("Inspector"));
        }

        /// <summary>明示契約違反はOmniValidatorで非自動修復のScene Errorにします。</summary>
        [Test]
        public void OmniValidator_ContractViolation_AppendsSceneError()
        {
            Scene scene = CreateRadialScene();
            Transform root = CreateRoot(scene, "Invalid Contract Root", Vector3.zero);
            Transform expected = CreateRoot(scene, "Expected Root", Vector3.zero);
            Transform actual = CreateRoot(scene, "Actual Root", Vector3.zero);
            OmniLightProbeSpaceRequirement requirement =
                root.gameObject.AddComponent<OmniLightProbeSpaceRequirement>();
            requirement.Configure(expected);
            root.GetComponent<OmniLightProbeSpace>().Configure(actual);
            Assert.DoesNotThrow(
                () => new OmniLightProbeSpaceBuildGuard().OnProcessScene(
                    scene,
                    null));
            OmniLightProbeSpaceValidationReport report = Analyze(
                scene,
                CreateProbeCube(Vector3.zero, 4.0f));
            var issues = new List<OmniIssue>();

            OmniValidator.AppendLightProbeSpaceIssueForTests(issues, report);

            Assert.That(issues, Has.Count.EqualTo(1));
            Assert.That(issues[0].Severity, Is.EqualTo(IssueSeverity.Error));
            Assert.That(issues[0].Category, Is.EqualTo(IssueCategory.Scene));
            Assert.That(issues[0].IsFixable, Is.False);
        }

        /// <summary>RequirementとSpaceの契約が一致すればBuild検証を通過します。</summary>
        [Test]
        public void BuildGuard_MatchingRequirementAndSpace_IsValid()
        {
            Scene scene = CreateScene();
            Transform root = CreateRoot(scene, "Contract Root", Vector3.zero);
            OmniLightProbeSpaceRequirement requirement =
                root.gameObject.AddComponent<OmniLightProbeSpaceRequirement>();
            OmniLightProbeSpace space = root.GetComponent<OmniLightProbeSpace>();
            requirement.Configure(null);
            space.Configure(null);

            Assert.That(
                OmniLightProbeSpaceBuildGuard.TryValidateContracts(
                    scene,
                    out string reason),
                Is.True,
                reason);
            Assert.DoesNotThrow(
                () => new OmniLightProbeSpaceBuildGuard().OnProcessScene(scene, null));
        }

        /// <summary>Requirementのない推定候補はBuild failureへ昇格せずSceneも変更しません。</summary>
        [Test]
        public void BuildGuard_WithoutRequirement_DoesNotFailOrMutateScene()
        {
            Scene scene = CreateRadialScene();
            Transform root = CreateRoot(
                scene,
                "Uncontracted Display Root",
                new Vector3(100.0f, 0.0f, 0.0f));
            CreateRenderer(scene, root, Vector3.zero);
            int componentsBefore = root.GetComponents<Component>().Length;

            Assert.DoesNotThrow(
                () => OmniLightProbeSpaceBuildGuard.ValidateOrThrowForTests(scene));

            Assert.That(
                root.GetComponents<Component>(),
                Has.Length.EqualTo(componentsBefore));
            Assert.That(root.GetComponent<OmniLightProbeSpace>(), Is.Null);
            Assert.That(
                root.GetComponent<OmniLightProbeSpaceRequirement>(),
                Is.Null);
        }

        /// <summary>期待Rootと実際の変換Rootが異なるBuildをfail-closedにします。</summary>
        [Test]
        public void BuildGuard_MismatchedBakedRoot_IsRejected()
        {
            Scene scene = CreateScene();
            Transform root = CreateRoot(scene, "Contract Root", Vector3.zero);
            Transform expected = CreateRoot(scene, "Expected Baked Root", Vector3.zero);
            Transform actual = CreateRoot(scene, "Actual Baked Root", Vector3.zero);
            OmniLightProbeSpaceRequirement requirement =
                root.gameObject.AddComponent<OmniLightProbeSpaceRequirement>();
            OmniLightProbeSpace space = root.GetComponent<OmniLightProbeSpace>();
            requirement.Configure(expected);
            space.Configure(actual);

            Assert.That(
                OmniLightProbeSpaceBuildGuard.TryValidateContracts(
                    scene,
                    out string reason),
                Is.False);
            StringAssert.Contains("does not match", reason);
            Assert.Throws<BuildFailedException>(
                () => OmniLightProbeSpaceBuildGuard.ValidateOrThrowForTests(scene));
        }

        /// <summary>Scene外のTransformを焼成Rootとして保存した契約を拒否します。</summary>
        [Test]
        public void BuildGuard_BakedRootFromAnotherScene_IsRejected()
        {
            Scene scene = CreateScene();
            Scene other = CreateScene();
            Transform root = CreateRoot(scene, "Contract Root", Vector3.zero);
            Transform foreign = CreateRoot(other, "Foreign Baked Root", Vector3.zero);
            OmniLightProbeSpaceRequirement requirement =
                root.gameObject.AddComponent<OmniLightProbeSpaceRequirement>();
            OmniLightProbeSpace space = root.GetComponent<OmniLightProbeSpace>();
            requirement.Configure(foreign);
            space.Configure(foreign);

            Assert.That(
                OmniLightProbeSpaceBuildGuard.TryValidateContracts(
                    scene,
                    out string reason),
                Is.False);
            StringAssert.Contains("same scene", reason);
        }

        /// <summary>TerminalSceneは URP サンプルの複製に置き換えられ、原点焼成空間の明示契約を持ちません。</summary>
        [Test]
        public void TerminalScene_HasNoLightProbeSpaceContractAfterUrpSampleReplacement()
        {
            const string scenePath = "Assets/Scenes/Terminal/TerminalScene.unity";
            Scene preview = EditorSceneManager.OpenPreviewScene(scenePath);
            try
            {
                var requirements = new List<OmniLightProbeSpaceRequirement>();
                foreach (GameObject root in preview.GetRootGameObjects())
                {
                    requirements.AddRange(
                        root.GetComponentsInChildren<OmniLightProbeSpaceRequirement>(true));
                }

                // 22e8343c で Terminal の Scene 群を URP サンプルの複製に置き換えたため、明示契約は無くなりました。
                // 契約が再び入ったら、この検査で気づきます（契約を戻すなら、このテストも戻す）。
                Assert.That(requirements, Is.Empty, scenePath);
                foreach (OmniLightProbeSpaceRequirement requirement in requirements)
                {
                    OmniLightProbeSpace space =
                        requirement.GetComponent<OmniLightProbeSpace>();
                    Assert.That(space, Is.Not.Null, requirement.name);
                    Assert.That(
                        space.BakedSpaceRoot == requirement.ExpectedBakedSpaceRoot,
                        Is.True,
                        requirement.name);
                    Assert.That(
                        requirement.ExpectedBakedSpaceRoot == null,
                        Is.True,
                        "TerminalSceneはUnityワールド原点のProbe bakeを表示Rootへ写像します。");
                }
            }
            finally
            {
                if (preview.IsValid())
                {
                    EditorSceneManager.ClosePreviewScene(preview);
                }
            }
        }

        private OmniLightProbeSpaceValidationReport Analyze(
            Scene scene,
            IReadOnlyList<Vector3> probes) =>
            OmniLightProbeSpaceValidator.AnalyzeSceneForTests(scene, probes);

        private Scene CreateRadialScene()
        {
            Scene scene = CreateScene();
            var cameraOwner = new GameObject("Radial Camera");
            SceneManager.MoveGameObjectToScene(cameraOwner, scene);
            cameraOwner.AddComponent<Camera>();
            cameraOwner.AddComponent<RadialCamera>();
            return scene;
        }

        private Scene CreateScene()
        {
            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene,
                NewSceneMode.Additive);
            string temporaryScenePath =
                "Assets/Omni/Development/Tests/Fixtures/" +
                $"OmniLightProbeSpaceValidatorTemp-{System.Guid.NewGuid():N}.unity";
            if (!EditorSceneManager.SaveScene(scene, temporaryScenePath, false))
            {
                EditorSceneManager.CloseScene(scene, true);
                throw new System.InvalidOperationException(
                    "Could not save the temporary additive validation Scene.");
            }
            m_Scenes.Add(scene);
            m_TemporaryScenePaths.Add(temporaryScenePath);
            return scene;
        }

        private static Transform CreateRoot(Scene scene, string name, Vector3 position)
        {
            var owner = new GameObject(name);
            SceneManager.MoveGameObjectToScene(owner, scene);
            owner.transform.position = position;
            return owner.transform;
        }

        private static System.Func<MeshRenderer, int, Material, bool> ReadUnmappedSceneMaterialPredicate()
        {
            System.Reflection.FieldInfo field = typeof(RadialSceneBatchRendererExclusion).GetField(
                "s_UnmappedSceneMaterial",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null,
                "RadialSceneBatchRendererExclusion.s_UnmappedSceneMaterial was not found.");
            return (System.Func<MeshRenderer, int, Material, bool>)field.GetValue(null);
        }

        private MeshRenderer CreateRenderer(
            Scene scene,
            Transform parent,
            Vector3 localPosition)
        {
            var owner = new GameObject("Probe Renderer");
            SceneManager.MoveGameObjectToScene(owner, scene);
            if (parent != null)
            {
                owner.transform.SetParent(parent, false);
            }
            owner.transform.localPosition = localPosition;
            MeshFilter filter = owner.AddComponent<MeshFilter>();
            var mesh = new Mesh
            {
                name = "Probe Renderer Triangle",
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.up },
                triangles = new[] { 0, 1, 2 },
            };
            m_Meshes.Add(mesh);
            filter.sharedMesh = mesh;
            MeshRenderer renderer = owner.AddComponent<MeshRenderer>();
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            m_Materials.Add(material);
            renderer.sharedMaterial = material;
            return renderer;
        }

        private static Vector3[] CreateProbeCube(Vector3 center, float size)
        {
            float extent = size * 0.5f;
            return new[]
            {
                center + new Vector3(-extent, -extent, -extent),
                center + new Vector3(-extent, -extent, extent),
                center + new Vector3(-extent, extent, -extent),
                center + new Vector3(-extent, extent, extent),
                center + new Vector3(extent, -extent, -extent),
                center + new Vector3(extent, -extent, extent),
                center + new Vector3(extent, extent, -extent),
                center + new Vector3(extent, extent, extent),
            };
        }
    }
}
