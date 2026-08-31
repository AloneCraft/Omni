using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Core;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Omni.BatchRendering.Tests
{
    /// <summary>
    /// Garden/Oasis等の通常Sceneと、Shader Graph専用テストの空Sceneで、
    /// Scene BRGが安全に待機・再構築できることを検証します。
    /// </summary>
    [TestFixture]
    public sealed class RadialSceneBatchRendererServiceTests
    {
        private readonly List<Object> m_Objects = new();
        private SceneSetup[] m_PreviousSceneSetup;
        private Scene m_TestScene;
        private RadialSceneBatchBackendMode m_PreviousMode;
        private RadialSceneBatchManifestTestState m_PreviousManifestState;

        [SetUp]
        public void SetUp()
        {
            m_PreviousMode = RadialBatchRendererRegistry.Mode;
            m_PreviousManifestState =
                RadialSceneBatchRendererService.CaptureManifestStateForTests();
            RadialBatchRendererRegistry.Mode = RadialSceneBatchBackendMode.Legacy;
            RadialSceneBatchRendererService.ProcessPendingChanges();
            RadialSceneBatchRendererService.ResetManifestStateForTests();

            m_PreviousSceneSetup = EditorSceneManager.GetSceneManagerSetup();
            bool previousIgnoreFailingMessages = LogAssert.ignoreFailingMessages;
            try
            {
                // 開いていたScene Viewの極端なカメラ座標に起因するUnity内部ログは、
                // 空テストSceneの生成対象とは無関係なので、この同期区間だけ除外します。
                LogAssert.ignoreFailingMessages = true;
                m_TestScene = EditorSceneManager.NewScene(
                    NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = previousIgnoreFailingMessages;
            }
        }

        [TearDown]
        public void TearDown()
        {
            RadialBatchRendererRegistry.Mode = RadialSceneBatchBackendMode.Legacy;
            RadialSceneBatchRendererService.ProcessPendingChanges();
            RadialSceneBatchRendererService.ResetManifestStateForTests();

            for (int index = m_Objects.Count - 1; index >= 0; index--)
            {
                if (m_Objects[index] != null)
                {
                    Object.DestroyImmediate(m_Objects[index]);
                }
            }
            m_Objects.Clear();

            if (m_PreviousSceneSetup != null && m_PreviousSceneSetup.Length > 0)
            {
                EditorSceneManager.RestoreSceneManagerSetup(m_PreviousSceneSetup);
            }

            RadialSceneBatchRendererService.RestoreManifestStateForTests(
                m_PreviousManifestState);
            RadialBatchRendererRegistry.Mode = m_PreviousMode;
        }

        /// <summary>互換RendererがないSceneは失敗ではなく停止中の正常状態になります。</summary>
        [Test]
        public void ProcessPendingChanges_EmptyScene_EntersQuietWaitingState()
        {
            SetManifest(CreateManifest());
            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.Zero);
            Assert.That(
                RadialSceneBatchRendererService.BackendState,
                Is.EqualTo(RadialBatchBackendState.Disabled));
            Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>空状態の再構築を繰り返してもエラーを発生させません。</summary>
        [Test]
        public void ProcessPendingChanges_EmptySceneRepeated_RemainsQuietAndStable()
        {
            SetManifest(CreateManifest());
            ProcessBrgRebuild();
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.Zero);
            Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// テスト用reset後も保存済みEditor Manifestを復元してからBRGへ戻せます。
        /// </summary>
        [Test]
        public void RestoreManifestStateForTests_BeforeBrgRebuild_AvoidsMissingManifestError()
        {
            SetManifest(CreateManifest());
            RadialSceneBatchManifestTestState savedState =
                RadialSceneBatchRendererService.CaptureManifestStateForTests();

            RadialSceneBatchRendererService.ResetManifestStateForTests();
            RadialSceneBatchRendererService.RestoreManifestStateForTests(savedState);
            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            Assert.That(RadialSceneBatchRendererService.BackendState,
                Is.EqualTo(RadialBatchBackendState.Disabled));
            Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>Domain Reload前世代のdriver破棄は新世代Manifestを消しません。</summary>
        [Test]
        public void NotifyDriverDestroyed_StaleDriver_PreservesManifest()
        {
            RadialBrgMaterialManifest manifest = CreateManifest();
            SetManifest(manifest);
            RadialSceneBatchRendererService.EnsureInitialized();
            var staleOwner = new GameObject("Stale BRG Driver");
            var staleDriver = staleOwner.AddComponent<RadialSceneBatchDriver>();
            m_Objects.Add(staleOwner);

            RadialSceneBatchRendererService.NotifyDriverDestroyed(staleDriver);

            RadialSceneBatchManifestTestState state =
                RadialSceneBatchRendererService.CaptureManifestStateForTests();
            Assert.That(state.EditorManifest, Is.SameAs(manifest));
        }

        /// <summary>Manifestが本当に存在しない場合は構成不備として報告します。</summary>
        [Test]
        public void ProcessPendingChanges_MissingManifest_RemainsFailure()
        {
            const string reason = "No active Scene BRG manifest entry is available.";
            LogAssert.Expect(LogType.Error, "[Omni][Scene BRG] " + reason);

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            Assert.That(RadialSceneBatchRendererService.BackendState,
                Is.EqualTo(RadialBatchBackendState.Disabled));
            Assert.That(RadialSceneBatchRendererService.LastFailureReason,
                Is.EqualTo(reason));
        }

        /// <summary>
        /// 最後の描画可能Meshがなくなった場合、BRG所有権を解放して通常Rendererへ戻します。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_LastMeshRemoved_RestoresLegacyRenderer()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out MeshFilter filter,
                out Material source,
                out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(renderer.forceRenderingOff, Is.True);

            filter.sharedMesh = null;
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.Zero);
            Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty);
            Assert.That(renderer.forceRenderingOff, Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void PrepareForEditorSceneTransition_ActiveBackend_ReleasesBeforeRendererDestruction()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(renderer.forceRenderingOff, Is.True);

            RadialSceneBatchRendererService.PrepareForEditorSceneTransition();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            Assert.That(
                RadialSceneBatchRendererService.BackendState,
                Is.EqualTo(RadialBatchBackendState.Disabled));
            Assert.That(renderer.forceRenderingOff, Is.False);
            Assert.That(
                RadialSceneBatchRendererService.IsRendererWarpExcludedForTests(renderer),
                Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// Culling診断のsequenceはbackendごとに0から始まるため、backendの置換・解放を
        /// 別世代として識別できなければ、実画面検証が更新停止と誤判定します。
        /// </summary>
        [Test]
        public void BackendGeneration_AdvancesForActivationReplacementAndRelease()
        {
            CreateRenderer(
                out _,
                out _,
                out Material source,
                out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            int beforeActivation =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;

            ProcessBrgRebuild();
            int afterActivation =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;

            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            int afterReplacement =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;

            RadialBatchRendererRegistry.Mode = RadialSceneBatchBackendMode.Legacy;
            RadialSceneBatchRendererService.ProcessPendingChanges();
            int afterRelease =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;

            Assert.That(afterActivation, Is.GreaterThan(beforeActivation));
            Assert.That(afterReplacement, Is.GreaterThan(afterActivation));
            Assert.That(afterRelease, Is.GreaterThan(afterReplacement));
            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>sidecar欠落は空状態へ降格せず、従来どおり実エラーにします。</summary>
        [Test]
        public void ProcessPendingChanges_SidecarMissing_RemainsFailure()
        {
            CreateRenderer(
                out _,
                out _,
                out _,
                out _);
            SetManifest(CreateManifest());
            LogAssert.Expect(
                LogType.Error,
                new Regex(
                    @"\[Omni\]\[Scene BRG\] Activation blocked: .*" +
                    "BRG sidecar is missing",
                    RegexOptions.CultureInvariant));

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            StringAssert.Contains(
                "BRG sidecar is missing",
                RadialSceneBatchRendererService.LastFailureReason);
        }

        /// <summary>
        /// 稼働後にsidecarが失われても、元Rendererとワープ経路の所有権を確実に戻します。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_SidecarRemovedAfterActivation_RestoresRendererOwnership()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(renderer.forceRenderingOff, Is.True);
            Assert.That(
                RadialSceneBatchRendererService.IsRendererWarpExcludedForTests(
                    renderer),
                Is.True);

            SetManifest(CreateManifest());
            LogAssert.Expect(
                LogType.Error,
                new Regex(
                    @"\[Omni\]\[Scene BRG\] Activation blocked: .*" +
                    "BRG sidecar is missing",
                    RegexOptions.CultureInvariant));
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            Assert.That(renderer.forceRenderingOff, Is.False);
            Assert.That(
                RadialSceneBatchRendererService.IsRendererWarpExcludedForTests(
                    renderer),
                Is.False);
        }

        /// <summary>
        /// Domain Reload直後にOmni MPBがnative Rendererへ残っていても、
        /// target registryを同期して外部MPBと誤判定しません。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_OmniPropertyBlockAfterReload_Activates()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            Shader radialShader = Shader.Find(
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit");
            Assert.That(radialShader, Is.Not.Null);
            source.shader = radialShader;
            sidecar.shader = radialShader;
            var block = new MaterialPropertyBlock();
            block.SetFloat("_RadialGlobal_UseRadialTransform", 1f);
            block.SetFloat("_RadialGlobal_UseRigidAnchor", 0f);
            block.SetFloat("_RadialGlobal_LabelVisible", 1f);
            renderer.SetPropertyBlock(block);
            SetManifest(CreateManifest(source, sidecar));

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(renderer.forceRenderingOff, Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 非Activeの島もBRG登録情報として保持するため、Domain Reload前にOmniが書いた
        /// MPBが残っていても外部MPBと誤認してはいけません。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_InactiveLegacyOmniPropertyBlockAfterReload_Activates()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            Shader radialShader = Shader.Find(
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit");
            Assert.That(radialShader, Is.Not.Null);
            source.shader = radialShader;
            sidecar.shader = radialShader;
            var block = new MaterialPropertyBlock();
            block.SetFloat("_RadialGlobal_UseRadialTransform", -1f);
            block.SetFloat("_RadialGlobal_UseRigidAnchor", 0f);
            block.SetFloat("_RadialGlobal_LabelVisible", 1f);
            renderer.SetPropertyBlock(block);
            renderer.gameObject.SetActive(false);
            SetManifest(CreateManifest(source, sidecar));

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(renderer.forceRenderingOff, Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 非Active Rendererの未知MPBは、Omniの残留MPBとして暗黙採用せず従来どおり拒否します。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_InactiveExternalPropertyBlock_RemainsRejected()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", Color.magenta);
            renderer.SetPropertyBlock(block);
            renderer.gameObject.SetActive(false);
            SetManifest(CreateManifest(source, sidecar));
            LogAssert.Expect(
                LogType.Error,
                new Regex(
                    @"\[Omni\]\[Scene BRG\] Activation blocked: .*" +
                    "external MaterialPropertyBlock",
                    RegexOptions.CultureInvariant));

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            StringAssert.Contains(
                "external MaterialPropertyBlock",
                RadialSceneBatchRendererService.LastFailureReason);
            var restored = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(restored);
            Assert.That(restored.GetColor("_BaseColor"), Is.EqualTo(Color.magenta));
        }

        /// <summary>通常のRepaint相当の更新ではLogical姿勢を再解決しません。</summary>
        [Test]
        public void UpdateResidentData_UnchangedLogicalResident_ResolvesZeroTimesAcross100Updates()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            renderer.gameObject.AddComponent<LogicalTransform>();
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline =
                RadialSceneBatchRendererService.LogicalPoseResolutionCountForDiagnostics;

            for (int index = 0; index < 100; index++)
            {
                RadialSceneBatchRendererService.ProcessPendingChanges();
            }

            Assert.That(
                RadialSceneBatchRendererService.LogicalPoseResolutionCountForDiagnostics,
                Is.EqualTo(baseline));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>複数residentのうち論理値が変わった対象だけを再解決します。</summary>
        [Test]
        public void UpdateResidentData_OneLogicalResidentChanged_ResolvesOnlyAffectedResident()
        {
            CreateRenderer(
                out MeshRenderer firstRenderer,
                out _,
                out Material source,
                out Material sidecar);
            LogicalTransform first =
                firstRenderer.gameObject.AddComponent<LogicalTransform>();
            DuplicateRenderer(firstRenderer, "Second Logical Resident");
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline =
                RadialSceneBatchRendererService.LogicalPoseResolutionCountForDiagnostics;

            first.LocalPosition = Vector("100", "0", "0");
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.LogicalPoseResolutionCountForDiagnostics,
                Is.EqualTo(baseline + 1));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>BRG residentでないLogicalTransformの変更はresidentを再解決しません。</summary>
        [Test]
        public void UpdateResidentData_UnrelatedLogicalTransformChanged_ResolvesZeroResidents()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            renderer.gameObject.AddComponent<LogicalTransform>();
            var unrelatedObject = new GameObject("Unrelated Logical Camera");
            SceneManager.MoveGameObjectToScene(unrelatedObject, m_TestScene);
            LogicalTransform unrelated = unrelatedObject.AddComponent<LogicalTransform>();
            m_Objects.Add(unrelatedObject);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline =
                RadialSceneBatchRendererService.LogicalPoseResolutionCountForDiagnostics;

            unrelated.LocalPosition = Vector("200", "0", "0");
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.LogicalPoseResolutionCountForDiagnostics,
                Is.EqualTo(baseline));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>論理親の変更はその子residentを再解決します。</summary>
        [Test]
        public void UpdateResidentData_LogicalParentChanged_ResolvesDescendantResident()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            var parentObject = new GameObject("Logical Parent");
            SceneManager.MoveGameObjectToScene(parentObject, m_TestScene);
            LogicalTransform parent = parentObject.AddComponent<LogicalTransform>();
            renderer.transform.SetParent(parentObject.transform, false);
            renderer.gameObject.AddComponent<LogicalTransform>();
            m_Objects.Add(parentObject);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline =
                RadialSceneBatchRendererService.LogicalPoseResolutionCountForDiagnostics;

            parent.LocalPosition = Vector("300", "0", "0");
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.LogicalPoseResolutionCountForDiagnostics,
                Is.EqualTo(baseline + 1));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>Logical owner配下の通常Transform変更も対象residentだけを再解決します。</summary>
        [Test]
        public void UpdateResidentData_OrdinaryChildTransformChanged_ResolvesChildResident()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            var ownerObject = new GameObject("Logical Owner");
            SceneManager.MoveGameObjectToScene(ownerObject, m_TestScene);
            ownerObject.AddComponent<LogicalTransform>();
            renderer.transform.SetParent(ownerObject.transform, false);
            m_Objects.Add(ownerObject);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline =
                RadialSceneBatchRendererService.LogicalPoseResolutionCountForDiagnostics;

            renderer.transform.localPosition = new Vector3(4f, 0f, 0f);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.LogicalPoseResolutionCountForDiagnostics,
                Is.EqualTo(baseline + 1));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>位置が同じままScaleだけ変わってもGPU用basisを更新します。</summary>
        [Test]
        public void UpdateResidentData_LogicalScaleChanged_UpdatesRadialBasis()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            LogicalTransform logical =
                renderer.gameObject.AddComponent<LogicalTransform>();
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();

            logical.LocalScale = Vector("3", "2", "1");
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                LogicalRenderPose.TryResolve(
                    renderer.transform, out LogicalRenderPose pose),
                Is.True);
            Assert.That(
                RadialTransform.TryCreate(
                    LogicalPosition3.Zero, in pose, out RadialTransform expected),
                Is.True);

            Assert.That(
                RadialSceneBatchRendererService.FirstResidentRadialBasisRow0ForDiagnostics,
                Is.EqualTo(expected.BasisRow0));
            Assert.That(
                RadialSceneBatchRendererService.FirstResidentRadialExponentsForDiagnostics.y,
                Is.EqualTo(expected.BasisExponent));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>Radial Shaderでも既知Omni値を持たないMPBは外部overrideとして拒否します。</summary>
        [Test]
        public void ProcessPendingChanges_RadialExternalPropertyBlock_RemainsRejected()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            Shader radialShader = Shader.Find(
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit");
            Assert.That(radialShader, Is.Not.Null);
            source.shader = radialShader;
            sidecar.shader = radialShader;
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", Color.cyan);
            renderer.SetPropertyBlock(block);
            SetManifest(CreateManifest(source, sidecar));
            LogAssert.Expect(
                LogType.Error,
                new Regex(
                    @"\[Omni\]\[Scene BRG\] Activation blocked: .*" +
                    "external MaterialPropertyBlock",
                    RegexOptions.CultureInvariant));

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            var restored = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(restored);
            Assert.That(restored.GetColor("_BaseColor"), Is.EqualTo(Color.cyan));
        }

        private void ProcessBrgRebuild()
        {
            RadialBatchRendererRegistry.Mode =
                RadialSceneBatchBackendMode.BatchRendererGroup;
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();
        }

        private void SetManifest(RadialBrgMaterialManifest manifest)
        {
            m_Objects.Add(manifest);
            RadialSceneBatchRendererService.SetEditorManifest(manifest);
        }

        private RadialBrgMaterialManifest CreateManifest(
            Material source = null,
            Material sidecar = null)
        {
            var manifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
            var entries = new List<RadialBrgMaterialManifestEntry>();
            if (source != null && sidecar != null)
            {
                var entry = new RadialBrgMaterialManifestEntry();
                entry.Initialize(source, sidecar, "test");
                entries.Add(entry);
            }
            manifest.ReplaceEntries(entries);
            return manifest;
        }

        private void CreateRenderer(
            out MeshRenderer renderer,
            out MeshFilter filter,
            out Material source,
            out Material sidecar)
        {
            var owner = new GameObject("Scene BRG Service Test Renderer");
            SceneManager.MoveGameObjectToScene(owner, m_TestScene);
            filter = owner.AddComponent<MeshFilter>();
            renderer = owner.AddComponent<MeshRenderer>();
            var mesh = new Mesh { name = "Scene BRG Service Test Mesh" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0.0f),
                new Vector3(0.5f, -0.5f, 0.0f),
                new Vector3(0.0f, 0.5f, 0.0f),
            };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.RecalculateBounds();
            filter.sharedMesh = mesh;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(shader, Is.Not.Null, "URP Lit Shaderが見つかりません");
            source = new Material(shader) { name = "Scene BRG Service Source" };
            sidecar = new Material(source)
            {
                name = "Scene BRG Service Sidecar",
                enableInstancing = true,
            };
            renderer.sharedMaterial = source;

            m_Objects.Add(owner);
            m_Objects.Add(mesh);
            m_Objects.Add(source);
            m_Objects.Add(sidecar);
        }

        private MeshRenderer DuplicateRenderer(MeshRenderer source, string name)
        {
            GameObject duplicate = Object.Instantiate(source.gameObject);
            duplicate.name = name;
            SceneManager.MoveGameObjectToScene(duplicate, m_TestScene);
            m_Objects.Add(duplicate);
            return duplicate.GetComponent<MeshRenderer>();
        }

        private static LogicalVector3 Vector(string x, string y, string z)
        {
            Assert.That(LogicalScalar.TryParse(x, out LogicalScalar sx), Is.True);
            Assert.That(LogicalScalar.TryParse(y, out LogicalScalar sy), Is.True);
            Assert.That(LogicalScalar.TryParse(z, out LogicalScalar sz), Is.True);
            return new LogicalVector3(sx, sy, sz);
        }
    }
}
