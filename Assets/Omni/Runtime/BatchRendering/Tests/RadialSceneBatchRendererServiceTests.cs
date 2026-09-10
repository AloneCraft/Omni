using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Core;
using Omni.Localization;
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
        private bool m_PreviousStableResidentCacheEnabled;
        private string m_PreviousLocale;
        /// <summary>manifest準備待機中は要求を保持し、公開後に一度だけ消化します。</summary>
        [Test]
        public void ProcessPendingChanges_PreparationPending_PreservesRequestUntilPublished()
        {
            RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.RebuildRequestedForDiagnostics, Is.True);
            SetManifest(CreateManifest());
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.RebuildRequestedForDiagnostics, Is.False);
            Assert.That(RadialSceneBatchRendererService.EditorManifestPreparationPendingForDiagnostics, Is.False);
            Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>準備待機中でもLegacyへの明示切替と所有権解放を妨げません。</summary>
        [Test]
        public void ProcessPendingChanges_PreparationPending_AllowsLegacyShutdown()
        {
            RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
            RadialBatchRendererRegistry.Mode = RadialSceneBatchBackendMode.Legacy;
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.RebuildRequestedForDiagnostics, Is.False);
            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [SetUp]
        public void SetUp()
        {
            // reasonの文言はTr()経由でロケール依存になったため、実行環境のEditor言語に
            // 関わらず結果が安定するよう、テスト中は明示的に英語へ固定します。
            m_PreviousLocale = OmniL10n.CurrentLocale;
            OmniL10n.SetLocale("en");
            m_PreviousMode = RadialBatchRendererRegistry.Mode;
            m_PreviousStableResidentCacheEnabled =
                RadialSceneBatchRendererService.StableResidentCacheEnabledForDebug;
            RadialSceneBatchRendererService.SetStableResidentCacheEnabledForDebug(true);
            m_PreviousManifestState =
                RadialSceneBatchRendererService.CaptureManifestStateForTests();
            RadialBatchRendererRegistry.Mode = RadialSceneBatchBackendMode.Legacy;
            RadialSceneBatchRendererService.ProcessPendingChanges();
            RadialSceneBatchRendererService.ResetResidentStateForTests();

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

            // NewScene自体がEditorSceneManager.sceneClosing経由でPrepareForEditorSceneTransition
            // を発火させ、s_EditorManifestPreparationPendingを再びtrueにする。各テスト本体を
            // 汚染しないよう、Scene差し替えが完了した後にもう一度リセットする。
            RadialSceneBatchRendererService.ResetManifestStateForTests();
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
            RadialSceneBatchRendererService.SetStableResidentCacheEnabledForDebug(
                m_PreviousStableResidentCacheEnabled);
            RadialBatchRendererRegistry.Mode = m_PreviousMode;
            OmniL10n.SetLocale(m_PreviousLocale);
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

        /// <summary>
        /// Editorのsidecar準備中だけは、空Manifestを恒久的な構成不備として報告しません。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_EditorManifestPreparationPending_SuppressesTransientMissingManifest()
        {
            RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty);
            LogAssert.NoUnexpectedReceived();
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

        /// <summary>
        /// Backend候補を再収集しても、同じRenderer entityのresident Handleは維持します。
        /// Backend generationとresident generationを同じ寿命へ束ねないための契約です。
        /// </summary>
        [Test]
        public void BackendReplacement_SameRenderer_PreservesStableResidentHandle()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer,
                    out RadialSceneResidentHandle before),
                Is.True);

            int backendGeneration =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            RadialSceneBatchRendererService.RequestRebuild();
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.GreaterThan(backendGeneration));
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer,
                    out RadialSceneResidentHandle after),
                Is.True);
            Assert.That(after, Is.EqualTo(before));
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// Logical回転は対象residentのBasis/Boundsだけを1 commitで更新し、
        /// Stable Handle、構造、Material cache、無関係residentを変えません。
        /// </summary>
        [Test]
        public void Rotation_UpdatesOneStableResidentAndOneGpuSlotWithoutRebuild()
        {
            CreateRenderer(
                out MeshRenderer changedRenderer,
                out _,
                out Material source,
                out Material sidecar);
            Omni.Logical.Transform changed =
                changedRenderer.gameObject.AddComponent<Omni.Logical.Transform>();
            MeshRenderer unchangedRenderer =
                DuplicateRenderer(changedRenderer, "Unchanged Logical Resident");
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    changedRenderer,
                    out RadialSceneResidentHandle changedBefore),
                Is.True);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    unchangedRenderer,
                    out RadialSceneResidentHandle unchangedBefore),
                Is.True);
            RadialSceneResidentVersionSnapshot versionsBefore =
                RadialSceneBatchRendererService.ResidentVersionsForDiagnostics;
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            Quaternion rotation = Quaternion.Euler(17f, 43f, -11f);
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                rotation.x, rotation.y, rotation.z, rotation.w,
                out Omni.Logical.Quaternion logicalRotation), Is.True);
            changed.LocalRotation = logicalRotation;
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    changedRenderer,
                    out RadialSceneResidentHandle changedAfter),
                Is.True);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    unchangedRenderer,
                    out RadialSceneResidentHandle unchangedAfter),
                Is.True);
            Assert.That(changedAfter, Is.EqualTo(changedBefore));
            Assert.That(unchangedAfter, Is.EqualTo(unchangedBefore));

            RadialSceneResidentDiagnostics diagnostics =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.Zero);
            Assert.That(diagnostics.DirtyResidentCount, Is.EqualTo(1));
            Assert.That(diagnostics.TransformUpdateCount, Is.EqualTo(1));
            Assert.That(diagnostics.BoundsUpdateCount, Is.EqualTo(1));
            Assert.That(diagnostics.MaterialUpdateCount, Is.Zero);
            Assert.That(diagnostics.GpuUploadResidentCount, Is.EqualTo(1));
            Assert.That(diagnostics.FullGpuUploadCount, Is.Zero);
            Assert.That(diagnostics.CommitCount, Is.EqualTo(1));

            RadialSceneResidentVersionSnapshot versionsAfter =
                RadialSceneBatchRendererService.ResidentVersionsForDiagnostics;
            Assert.That(versionsAfter.StructuralVersion,
                Is.EqualTo(versionsBefore.StructuralVersion));
            Assert.That(versionsAfter.MaterialVersion,
                Is.EqualTo(versionsBefore.MaterialVersion));
            Assert.That(versionsAfter.TransformVersion,
                Is.EqualTo(versionsBefore.TransformVersion + 1UL));
            Assert.That(versionsAfter.BoundsVersion,
                Is.EqualTo(versionsBefore.BoundsVersion + 1UL));
            Assert.That(versionsAfter.GpuUploadVersion,
                Is.EqualTo(versionsBefore.GpuUploadVersion + 1UL));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 通常TransformのMove/Rotate/Scaleも同じHandleのmatrix/boundsだけを更新します。
        /// </summary>
        [TestCase("Move")]
        [TestCase("Rotate")]
        [TestCase("Scale")]
        public void NativeTransformChange_UpdatesOneStableResidentAndOneGpuSlotWithoutRebuild(
            string operation)
        {
            CreateRenderer(
                out MeshRenderer changedRenderer,
                out _,
                out Material source,
                out Material sidecar);
            MeshRenderer unchangedRenderer =
                DuplicateRenderer(changedRenderer, "Unchanged Native Resident");
            unchangedRenderer.transform.localPosition = Vector3.right * 4f;
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    changedRenderer,
                    out RadialSceneResidentHandle changedBefore),
                Is.True);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    unchangedRenderer,
                    out RadialSceneResidentHandle unchangedBefore),
                Is.True);
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            switch (operation)
            {
                case "Move":
                    changedRenderer.transform.localPosition = new Vector3(2f, -1f, 3f);
                    break;
                case "Rotate":
                    changedRenderer.transform.localRotation = Quaternion.Euler(13f, 37f, -9f);
                    break;
                case "Scale":
                    changedRenderer.transform.localScale = new Vector3(1.5f, 0.75f, 2f);
                    break;
                default:
                    Assert.Fail($"Unknown operation: {operation}");
                    break;
            }

            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    changedRenderer,
                    out RadialSceneResidentHandle changedAfter),
                Is.True);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    unchangedRenderer,
                    out RadialSceneResidentHandle unchangedAfter),
                Is.True);
            Assert.That(changedAfter, Is.EqualTo(changedBefore));
            Assert.That(unchangedAfter, Is.EqualTo(unchangedBefore));

            RadialSceneResidentDiagnostics diagnostics =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.Zero);
            Assert.That(diagnostics.DirtyResidentCount, Is.EqualTo(1));
            Assert.That(diagnostics.TransformUpdateCount, Is.EqualTo(1));
            Assert.That(diagnostics.BoundsUpdateCount, Is.EqualTo(1));
            Assert.That(diagnostics.MaterialUpdateCount, Is.Zero);
            Assert.That(diagnostics.GpuUploadResidentCount, Is.EqualTo(1));
            Assert.That(diagnostics.FullGpuUploadCount, Is.Zero);
            Assert.That(diagnostics.CommitCount, Is.EqualTo(1));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 同じGPU page内の動的追加は既存backendと既存Handleを維持し、追加slotだけを
        /// residentへPatchします。Galaxy再生中の生成物で全Scene再構築を起こさない契約です。
        /// </summary>
        [Test]
        public void DynamicPatch_AddWithinResidentPage_PreservesExistingHandleWithoutRebuild()
        {
            CreateRenderer(
                out MeshRenderer existingRenderer,
                out _,
                out Material source,
                out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    existingRenderer,
                    out RadialSceneResidentHandle existingBefore),
                Is.True);
            int backendGeneration =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            MeshRenderer addedRenderer = CreateRendererSharing(
                existingRenderer,
                "Dynamically Added Resident");
            RadialBatchInstanceHandle runtimeHandle =
                RadialBatchRendererRegistry.Register(addedRenderer);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    existingRenderer,
                    out RadialSceneResidentHandle existingAfter),
                Is.True);
            Assert.That(existingAfter, Is.EqualTo(existingBefore));
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    addedRenderer,
                    out RadialSceneResidentHandle addedHandle),
                Is.True);
            Assert.That(addedHandle, Is.Not.EqualTo(existingBefore));
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(2));
            Assert.That(addedRenderer.forceRenderingOff, Is.True);
            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.EqualTo(backendGeneration));

            RadialSceneResidentDiagnostics diagnostics =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.Zero);
            Assert.That(diagnostics.PatchCount, Is.EqualTo(1));
            Assert.That(diagnostics.ResidentAddedCount, Is.EqualTo(1));
            Assert.That(diagnostics.ResidentRemovedCount, Is.Zero);
            Assert.That(diagnostics.GpuUploadResidentCount, Is.EqualTo(1));
            Assert.That(diagnostics.FullGpuUploadCount, Is.Zero);
            LogAssert.NoUnexpectedReceived();
            Assert.That(
                RadialBatchRendererRegistry.Unregister(runtimeHandle),
                Is.True);
        }

        /// <summary>
        /// 予約pageを使い切る追加は、旧backendを途中解放せず容量拡張Rebuildへ昇格し、
        /// 既存resident Handleを維持したまま新Rendererも有効化します。
        /// </summary>
        [Test]
        public void DynamicPatch_PageOverflow_AtomicallyRebuildsAndPreservesExistingHandle()
        {
            CreateRenderer(
                out MeshRenderer firstRenderer,
                out _,
                out Material source,
                out Material sidecar);
            for (int index = 1; index < 255; index++)
            {
                CreateRendererSharing(firstRenderer, $"Resident Page {index}");
            }

            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(255));
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    firstRenderer,
                    out RadialSceneResidentHandle firstBefore),
                Is.True);
            int backendGeneration =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            MeshRenderer overflowRenderer =
                CreateRendererSharing(firstRenderer, "Resident Page Overflow");
            RadialBatchInstanceHandle runtimeHandle =
                RadialBatchRendererRegistry.Register(overflowRenderer);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(256));
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    firstRenderer,
                    out RadialSceneResidentHandle firstAfter),
                Is.True);
            Assert.That(firstAfter, Is.EqualTo(firstBefore));
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    overflowRenderer,
                    out _),
                Is.True);
            Assert.That(overflowRenderer.forceRenderingOff, Is.True);
            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.GreaterThan(backendGeneration));

            RadialSceneResidentDiagnostics diagnostics =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.EqualTo(1));
            Assert.That(diagnostics.PatchCount, Is.Zero);
            LogAssert.NoUnexpectedReceived();
            Assert.That(
                RadialBatchRendererRegistry.Unregister(runtimeHandle),
                Is.True);
        }

        /// <summary>
        /// 動的削除は対象slotだけを解放し、残存RendererのHandleとbackend世代を維持します。
        /// </summary>
        [Test]
        public void DynamicPatch_DestroyedRenderer_ReleasesOnlyRemovedSlot()
        {
            // Editorで開いていた別Sceneの明示登録がDomain状態に残っていても、このテストが
            // 追加・破棄した1件だけを検証できるよう基準値を保持します。
            int registeredBefore = RadialBatchRendererRegistry.RegisteredRendererCount;
            CreateRenderer(
                out MeshRenderer survivorRenderer,
                out _,
                out Material source,
                out Material sidecar);
            MeshRenderer removedRenderer = CreateRendererSharing(
                survivorRenderer,
                "Resident Removed At Runtime");
            RadialBatchRendererRegistry.Register(removedRenderer);
            ulong removedEntityId = EntityId.ToULong(removedRenderer.GetEntityId());
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    survivorRenderer,
                    out RadialSceneResidentHandle survivorBefore),
                Is.True);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    removedRenderer,
                    out _),
                Is.True);
            int backendGeneration =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            Object.DestroyImmediate(removedRenderer.gameObject);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    survivorRenderer,
                    out RadialSceneResidentHandle survivorAfter),
                Is.True);
            Assert.That(survivorAfter, Is.EqualTo(survivorBefore));
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForEntityDiagnostics(
                    removedEntityId,
                    out _),
                Is.False);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.EqualTo(backendGeneration));

            RadialSceneResidentDiagnostics diagnostics =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.Zero);
            Assert.That(diagnostics.PatchCount, Is.EqualTo(1));
            Assert.That(diagnostics.ResidentAddedCount, Is.Zero);
            Assert.That(diagnostics.ResidentRemovedCount, Is.EqualTo(1));
            Assert.That(
                RadialBatchRendererRegistry.RegisteredRendererCount,
                Is.EqualTo(registeredBefore));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 非アクティブとRenderer.enabled=falseはresident登録を解放せず、可視IDだけを
        /// 切り替えます。復帰後も同じHandleを使用します。
        /// </summary>
        [Test]
        public void VisibilityChange_InactiveAndRendererDisabled_PreservesResidentHandle()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            RadialBatchInstanceHandle runtimeHandle =
                RadialBatchRendererRegistry.Register(renderer);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer,
                    out RadialSceneResidentHandle before),
                Is.True);
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            renderer.gameObject.SetActive(false);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentEnabledForDiagnostics(
                    before,
                    out bool inactiveEnabled),
                Is.True);
            Assert.That(inactiveEnabled, Is.False);

            renderer.gameObject.SetActive(true);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentEnabledForDiagnostics(
                    before,
                    out bool reactivatedEnabled),
                Is.True);
            Assert.That(reactivatedEnabled, Is.True);

            renderer.enabled = false;
            Assert.That(
                RadialBatchRendererRegistry.MarkDirty(
                    runtimeHandle,
                    RadialBatchDirtyFlags.Visibility),
                Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentEnabledForDiagnostics(
                    before,
                    out bool rendererDisabled),
                Is.True);
            Assert.That(rendererDisabled, Is.False);

            renderer.enabled = true;
            Assert.That(
                RadialBatchRendererRegistry.MarkDirty(
                    runtimeHandle,
                    RadialBatchDirtyFlags.Visibility),
                Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentEnabledForDiagnostics(
                    before,
                    out bool rendererEnabled),
                Is.True);
            Assert.That(rendererEnabled, Is.True);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer,
                    out RadialSceneResidentHandle after),
                Is.True);
            Assert.That(after, Is.EqualTo(before));

            RadialSceneResidentDiagnostics diagnostics =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.Zero);
            Assert.That(diagnostics.ResidentAddedCount, Is.Zero);
            Assert.That(diagnostics.ResidentRemovedCount, Is.Zero);
            Assert.That(diagnostics.GpuUploadResidentCount, Is.Zero);
            Assert.That(diagnostics.VisibilityUpdateCount, Is.EqualTo(4));
            LogAssert.NoUnexpectedReceived();
            Assert.That(
                RadialBatchRendererRegistry.Unregister(runtimeHandle),
                Is.True);
        }

        /// <summary>
        /// Register時点ですでに非アクティブかつRenderer無効でもresidentへ登録し、
        /// 可視IDだけを出さずに保持します。後から有効化しても同じHandleを使用します。
        /// </summary>
        [Test]
        public void DynamicPatch_RegisterInitiallyInactiveAndDisabled_ReusesResidentOnShow()
        {
            CreateRenderer(
                out MeshRenderer existingRenderer,
                out _,
                out Material source,
                out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            MeshRenderer hiddenRenderer = CreateRendererSharing(
                existingRenderer,
                "Initially Inactive Resident");
            hiddenRenderer.enabled = false;
            hiddenRenderer.gameObject.SetActive(false);
            RadialBatchInstanceHandle runtimeHandle =
                RadialBatchRendererRegistry.Register(hiddenRenderer);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    hiddenRenderer,
                    out RadialSceneResidentHandle hiddenHandle),
                Is.True);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentEnabledForDiagnostics(
                    hiddenHandle,
                    out bool initiallyVisible),
                Is.True);
            Assert.That(initiallyVisible, Is.False);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(2));

            hiddenRenderer.gameObject.SetActive(true);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentEnabledForDiagnostics(
                    hiddenHandle,
                    out bool activeButDisabled),
                Is.True);
            Assert.That(activeButDisabled, Is.False);

            hiddenRenderer.enabled = true;
            Assert.That(
                RadialBatchRendererRegistry.MarkDirty(
                    runtimeHandle,
                    RadialBatchDirtyFlags.Visibility),
                Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentEnabledForDiagnostics(
                    hiddenHandle,
                    out bool shown),
                Is.True);
            Assert.That(shown, Is.True);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    hiddenRenderer,
                    out RadialSceneResidentHandle shownHandle),
                Is.True);
            Assert.That(shownHandle, Is.EqualTo(hiddenHandle));

            RadialSceneResidentDiagnostics diagnostics =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.Zero);
            Assert.That(diagnostics.ResidentAddedCount, Is.EqualTo(1));
            Assert.That(diagnostics.ResidentRemovedCount, Is.Zero);
            Assert.That(diagnostics.VisibilityUpdateCount, Is.EqualTo(1));
            LogAssert.NoUnexpectedReceived();
            Assert.That(
                RadialBatchRendererRegistry.Unregister(runtimeHandle),
                Is.True);
        }

        /// <summary>
        /// 明示Unregisterされた生存中Rendererは自動Scene走査で再登録されず、
        /// 再Registerしたときだけ新世代Handleでresidentへ戻ります。
        /// </summary>
        [Test]
        public void ExplicitUnregister_LiveRenderer_RemainsExcludedUntilReregister()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            RadialBatchInstanceHandle registration =
                RadialBatchRendererRegistry.Register(renderer);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer,
                    out RadialSceneResidentHandle before),
                Is.True);
            int backendGeneration =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            renderer.gameObject.SetActive(false);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                RadialBatchRendererRegistry.Unregister(registration),
                Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer,
                    out _),
                Is.False);
            Assert.That(renderer.forceRenderingOff, Is.False);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.Zero);
            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.EqualTo(backendGeneration));

            // 同じSceneをもう一度差分検査しても、明示解除は勝手に取り消されません。
            RadialSceneBatchRendererService.RequestPatch();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer,
                    out _),
                Is.False);

            renderer.gameObject.SetActive(true);
            RadialBatchInstanceHandle reregistered =
                RadialBatchRendererRegistry.Register(renderer);
            Assert.That(reregistered.Generation, Is.Not.EqualTo(registration.Generation));
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer,
                    out RadialSceneResidentHandle after),
                Is.True);
            Assert.That(after, Is.Not.EqualTo(before));
            Assert.That(renderer.forceRenderingOff, Is.True);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.EqualTo(backendGeneration));

            RadialSceneResidentDiagnostics diagnostics =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.Zero);
            Assert.That(diagnostics.PatchCount, Is.EqualTo(2));
            Assert.That(diagnostics.ResidentAddedCount, Is.EqualTo(1));
            Assert.That(diagnostics.ResidentRemovedCount, Is.EqualTo(1));
            LogAssert.NoUnexpectedReceived();
            Assert.That(
                RadialBatchRendererRegistry.Unregister(reregistered),
                Is.True);
        }

        /// <summary>
        /// Debug比較でStable Resident Cacheを切った場合だけ、同じ構造通知を従来の
        /// backend全再構築へ送ります。設定既定値は有効です。
        /// </summary>
        [Test]
        public void StableResidentCacheDebugMode_Disabled_UsesFullBackendRebuild()
        {
            CreateRenderer(
                out MeshRenderer existingRenderer,
                out _,
                out Material source,
                out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(
                RadialSceneBatchRendererService.StableResidentCacheEnabledForDebug,
                Is.True);
            int backendGeneration =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            CreateRendererSharing(existingRenderer, "Debug Cache Disabled Resident");
            RadialSceneBatchRendererService.SetStableResidentCacheEnabledForDebug(false);
            RadialSceneBatchRendererService.RequestPatch();
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.GreaterThan(backendGeneration));
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(2));
            RadialSceneResidentDiagnostics diagnostics =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.EqualTo(1));
            Assert.That(diagnostics.PatchCount, Is.Zero);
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
        public void UpdateResidentData_UnchangedResident_ResolvesZeroTimesAcross100Updates()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline =
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;

            for (int index = 0; index < 100; index++)
            {
                RadialSceneBatchRendererService.ProcessPendingChanges();
            }

            Assert.That(
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics,
                Is.EqualTo(baseline));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>複数residentのうち論理値が変わった対象だけを再解決します。</summary>
        [Test]
        public void UpdateResidentData_OneResidentChanged_ResolvesOnlyAffectedResident()
        {
            CreateRenderer(
                out MeshRenderer firstRenderer,
                out _,
                out Material source,
                out Material sidecar);
            Omni.Logical.Transform first =
                firstRenderer.gameObject.AddComponent<Omni.Logical.Transform>();
            DuplicateRenderer(firstRenderer, "Second Logical Resident");
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline =
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;

            first.LocalPosition = Vector("100", "0", "0");
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics,
                Is.EqualTo(baseline + 1));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>BRG residentでないLogicalTransformの変更はresidentを再解決しません。</summary>
        [Test]
        public void UpdateResidentData_UnrelatedTransformChanged_ResolvesZeroResidents()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            var unrelatedObject = new GameObject("Unrelated Logical Camera");
            SceneManager.MoveGameObjectToScene(unrelatedObject, m_TestScene);
            Omni.Logical.Transform unrelated = unrelatedObject.AddComponent<Omni.Logical.Transform>();
            m_Objects.Add(unrelatedObject);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline =
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;

            unrelated.LocalPosition = Vector("200", "0", "0");
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics,
                Is.EqualTo(baseline));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>論理親の変更はその子residentを再解決します。</summary>
        [Test]
        public void UpdateResidentData_ParentChanged_ResolvesDescendantResident()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            var parentObject = new GameObject("Logical Parent");
            SceneManager.MoveGameObjectToScene(parentObject, m_TestScene);
            Omni.Logical.Transform parent = parentObject.AddComponent<Omni.Logical.Transform>();
            renderer.transform.SetParent(parentObject.transform, false);
            renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            m_Objects.Add(parentObject);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline =
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;

            parent.LocalPosition = Vector("300", "0", "0");
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics,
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
            ownerObject.AddComponent<Omni.Logical.Transform>();
            renderer.transform.SetParent(ownerObject.transform, false);
            m_Objects.Add(ownerObject);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline =
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;

            renderer.transform.localPosition = new Vector3(4f, 0f, 0f);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics,
                Is.EqualTo(baseline + 1));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>位置が同じままScaleだけ変わってもGPU用basisを更新します。</summary>
        [Test]
        public void UpdateResidentData_ScaleChanged_UpdatesRadialBasis()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            Omni.Logical.Transform logical =
                renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();

            logical.LocalScale = Vector("3", "2", "1");
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                Omni.Logical.RenderPose.TryResolve(
                    renderer.transform, out Omni.Logical.RenderPose pose),
                Is.True);
            Assert.That(
                Omni.Rendering.Radial.DrawTransform.TryCreate(
                    Omni.Logical.Position3.Zero, in pose, out Omni.Rendering.Radial.DrawTransform expected),
                Is.True);

            Assert.That(
                RadialSceneBatchRendererService.FirstResidentRadialBasisRow0ForDiagnostics,
                Is.EqualTo(expected.BasisRow0));
            Assert.That(
                RadialSceneBatchRendererService.FirstResidentRadialExponentsForDiagnostics.y,
                Is.EqualTo(expected.BasisExponent));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 位置が変わらないLogical回転だけでも、同一Editor更新内の複数通知を1回へ集約し、
        /// 次の明示的な安全境界で対象residentだけをGPU用basisへ反映します。
        /// </summary>
        [Test]
        public void RotationChanges_CoalesceOneScheduledResidentCommitAndUpdateBasis()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            Omni.Logical.Transform logical =
                renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchRendererService.ResetEditorResidentDataUpdateDiagnosticsForTests();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentDiagnostics(
                    renderer,
                    logical,
                    out int residentIndex,
                    out int dependencyResidentCount,
                    out bool dependencyContainsResident),
                Is.True);
            Assert.That(residentIndex, Is.GreaterThan(0));
            Assert.That(dependencyResidentCount, Is.EqualTo(1));
            Assert.That(dependencyContainsResident, Is.True);
            Assert.That(
                RadialSceneBatchRendererService.ChangeEventsSubscribedForDiagnostics,
                Is.True);
            int baselineResolutions =
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;
            int baselineNotifications =
                RadialSceneBatchRendererService.PoseNotificationCountForDiagnostics;

            Quaternion first = Quaternion.Euler(9f, 31f, -7f);
            Quaternion second = Quaternion.Euler(-13f, 47f, 21f);
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                first.x, first.y, first.z, first.w,
                out Omni.Logical.Quaternion firstRotation), Is.True);
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                second.x, second.y, second.z, second.w,
                out Omni.Logical.Quaternion secondRotation), Is.True);

            logical.LocalRotation = firstRotation;
            logical.LocalRotation = secondRotation;

            Assert.That(
                RadialSceneBatchRendererService.EditorResidentDataUpdateScheduledForDiagnostics,
                Is.True);
            Assert.That(
                RadialSceneBatchRendererService.EditorResidentDataUpdateScheduleCountForDiagnostics,
                Is.EqualTo(1));
            Assert.That(
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics,
                Is.EqualTo(baselineResolutions));
            Assert.That(
                RadialSceneBatchRendererService.PoseNotificationCountForDiagnostics,
                Is.EqualTo(baselineNotifications + 2));
            Assert.That(
                RadialSceneBatchRendererService.UnmatchedPoseNotificationCountForDiagnostics,
                Is.Zero);

            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.EditorResidentDataUpdateScheduledForDiagnostics,
                Is.False);
            Assert.That(
                RadialSceneBatchRendererService.EditorResidentDataCommitCountForDiagnostics,
                Is.EqualTo(1));
            Assert.That(
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics,
                Is.EqualTo(baselineResolutions + 1));
            Assert.That(
                Omni.Logical.RenderPose.TryResolve(
                    renderer.transform, out Omni.Logical.RenderPose pose),
                Is.True);
            Assert.That(
                Omni.Rendering.Radial.DrawTransform.TryCreate(
                    Omni.Logical.Position3.Zero, in pose, out Omni.Rendering.Radial.DrawTransform expected),
                Is.True);
            Assert.That(
                RadialSceneBatchRendererService.FirstResidentRadialBasisRow0ForDiagnostics,
                Is.EqualTo(expected.BasisRow0));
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

        private MeshRenderer CreateRendererSharing(MeshRenderer source, string name)
        {
            var owner = new GameObject(name);
            SceneManager.MoveGameObjectToScene(owner, m_TestScene);
            var filter = owner.AddComponent<MeshFilter>();
            var renderer = owner.AddComponent<MeshRenderer>();
            filter.sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
            renderer.sharedMaterials = source.sharedMaterials;
            m_Objects.Add(owner);
            return renderer;
        }

        private static Omni.Logical.Vector3 Vector(string x, string y, string z)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(x, out Omni.Logical.Scalar sx), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse(y, out Omni.Logical.Scalar sy), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse(z, out Omni.Logical.Scalar sz), Is.True);
            return new Omni.Logical.Vector3(sx, sy, sz);
        }
    }
}
