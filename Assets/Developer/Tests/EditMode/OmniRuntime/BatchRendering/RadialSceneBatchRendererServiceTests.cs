using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Core;
using Omni.Lighting;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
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
        private System.Func<MeshRenderer, int, Material, bool> m_PreviousUnmappedSceneMaterial;
        private bool m_UnmappedSceneMaterialSaved;

        /// <summary>
        /// Space追加とConfigureが同じ変更境界で複数通知しても、専用reasonの再構築は1回へ集約します。
        /// </summary>
        [Test]
        public void LightProbeSpaceChange_QueuesOneDedicatedRebuild()
        {
            SetManifest(CreateManifest());
            ProcessBrgRebuild();
            int attemptsBefore =
                RadialSceneBatchRendererService.RebuildAttemptCount;

            var displayRoot = new GameObject("Light Probe Display Root");
            var bakedRoot = new GameObject("Light Probe Baked Root");
            SceneManager.MoveGameObjectToScene(displayRoot, m_TestScene);
            SceneManager.MoveGameObjectToScene(bakedRoot, m_TestScene);
            m_Objects.Add(displayRoot);
            m_Objects.Add(bakedRoot);

            OmniLightProbeSpace space =
                displayRoot.AddComponent<OmniLightProbeSpace>();
            space.Configure(bakedRoot.transform);
            Assert.That(
                RadialSceneBatchRendererService.RebuildRequestedForDiagnostics,
                Is.True);

            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.RebuildAttemptCount,
                Is.EqualTo(attemptsBefore + 1));
            Assert.That(
                (RadialSceneBatchRendererService.LastRebuildReasons &
                 RadialSceneBatchRebuildReason.LightProbeSpaceChanged) != 0,
                Is.True);
            Assert.That(
                RadialSceneBatchRendererService.RebuildRequestedForDiagnostics,
                Is.False);
        }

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

        /// <summary>月面LODの同一Mesh更新は、Boundsだけを反映してBRG世代・所有権を維持します。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void MeshVertexData_RefreshesBoundsWithoutBackendRebuild(bool logical)
        {
            CreateRenderer(out MeshRenderer renderer, out MeshFilter filter, out Material source, out Material sidecar);
            Mesh mesh = filter.sharedMesh;
            if (logical) renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            renderer.enabled = false;
            RadialBatchInstanceHandle runtime = RadialBatchRendererRegistry.Register(renderer);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(renderer, out RadialSceneResidentHandle before), Is.True);
            int generation = RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();
            mesh.bounds = new Bounds(new Vector3(4, 5, 6), new Vector3(20, 30, 40));
            // 予約された新フラグを数値で送り、旧実装でもコンパイルして未反映を検出します。
            Assert.That(RadialBatchRendererRegistry.MarkDirty(runtime, (RadialBatchDirtyFlags)16), Is.True);
            Assert.That(RadialBatchRendererRegistry.MarkDirty(runtime, (RadialBatchDirtyFlags)16), Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            object backend = typeof(RadialSceneBatchRendererService).GetField("s_Backend", flags).GetValue(null);
            flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var centers = (Unity.Collections.NativeArray<Vector3>)backend.GetType().GetField("m_LocalBoundsCenter", flags).GetValue(backend);
            var extents = (Unity.Collections.NativeArray<Vector3>)backend.GetType().GetField("m_LocalBoundsExtents", flags).GetValue(backend);
            object instances = backend.GetType().GetField("m_Instances", flags).GetValue(backend);
            object instance = instances.GetType().GetProperty("Item").GetValue(instances, new object[] { before.Slot });
            Assert.That(centers[before.Slot], Is.EqualTo(mesh.bounds.center));
            Assert.That(extents[before.Slot], Is.EqualTo(mesh.bounds.extents));
            Assert.That(instance.GetType().GetField("Center").GetValue(instance), Is.EqualTo(renderer.localToWorldMatrix.MultiplyPoint3x4(mesh.bounds.center)));
            Assert.That(instance.GetType().GetField("Extents").GetValue(instance), Is.EqualTo(mesh.bounds.extents));
            Assert.That(instance.GetType().GetField("Enabled").GetValue(instance), Is.EqualTo((byte)0));
            Assert.That(RadialSceneBatchRendererService.BackendGenerationForDiagnostics, Is.EqualTo(generation));
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(renderer, out RadialSceneResidentHandle after), Is.True);
            Assert.That(after, Is.EqualTo(before));
            var diagnostics = RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.Zero);
            Assert.That(diagnostics.BoundsUpdateCount, Is.EqualTo(1));
            Assert.That(diagnostics.GpuUploadResidentCount, Is.Zero);
            Assert.That(RadialBatchRendererRegistry.Unregister(runtime), Is.True);
        }

        /// <summary>
        /// 月面の岩が二重バッファMeshを切り替えても、residentの所有権とHandleを維持し、
        /// 対象slotのMesh bindingだけを差し替えます。
        /// </summary>
        [Test]
        public void MeshBinding_RebindsAlternateMeshWithoutBackendRebuild()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out MeshFilter filter,
                out Material source,
                out Material sidecar);
            RadialBatchInstanceHandle runtime =
                RadialBatchRendererRegistry.Register(renderer);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchBackend backend = CameraTestBackend();
            int generation =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer,
                    out RadialSceneResidentHandle before),
                Is.True);

            Mesh alternate = Object.Instantiate(filter.sharedMesh);
            alternate.name = "Scene BRG Alternate Dynamic Mesh";
            alternate.vertices = new[]
            {
                new Vector3(-2.0f, -1.0f, 0.0f),
                new Vector3(2.0f, -1.0f, 0.0f),
                new Vector3(0.0f, 3.0f, 0.0f),
            };
            alternate.RecalculateBounds();
            m_Objects.Add(alternate);
            filter.sharedMesh = alternate;
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            // 予約するMeshBindingフラグを数値で送り、旧実装でもコンパイルして未接続を検出します。
            Assert.That(
                RadialBatchRendererRegistry.MarkDirty(
                    runtime,
                    (RadialBatchDirtyFlags)32),
                Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(CameraTestBackend(), Is.SameAs(backend));
            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.EqualTo(generation));
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer,
                    out RadialSceneResidentHandle after),
                Is.True);
            Assert.That(after, Is.EqualTo(before));
            var flags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            var meshes = (Mesh[])backend.GetType()
                .GetField("m_MeshByResident", flags)
                .GetValue(backend);
            Assert.That(meshes[before.Slot], Is.SameAs(alternate));
            Assert.That(
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics
                    .RebuildCount,
                Is.Zero);
            Assert.That(
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics
                    .ResidentRebindCount,
                Is.EqualTo(1));
            Assert.That(
                RadialBatchRendererRegistry.Unregister(runtime),
                Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>membership追加と同フレームのLogical変更も、既存residentへ反映されます。</summary>
        [Test]
        public void DynamicPatch_ConcurrentLogicalChange_IsCommittedWithoutRebuild()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out Material source, out Material sidecar);
            var logical = renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int generation = RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            int resolutions = RadialSceneBatchRendererService.BuildPoseResolutionCountForDiagnostics;
            logical.LocalScale = Vector("3", "2", "1");
            MeshRenderer added = CreateRendererSharing(renderer, "Concurrent New Resident");
            RadialBatchInstanceHandle runtime = RadialBatchRendererRegistry.Register(added);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose), Is.True);
            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(Omni.Logical.Position3.Zero, in pose,
                out Omni.Rendering.Radial.DrawTransform expected), Is.True);
            Assert.That(RadialSceneBatchRendererService.FirstResidentRadialBasisRow0ForDiagnostics, Is.EqualTo(expected.BasisRow0));
            Assert.That(RadialSceneBatchRendererService.BackendGenerationForDiagnostics, Is.EqualTo(generation));
            Assert.That(RadialSceneBatchRendererService.BuildPoseResolutionCountForDiagnostics, Is.EqualTo(resolutions + 1));
            Assert.That(RadialBatchRendererRegistry.Unregister(runtime), Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>月面LODの新しい枝の生成・有効化・破棄は、既存の別枝の姿勢を失効させません。</summary>
        [Test]
        public void HierarchyChange_UnrelatedBranch_ResolvesZeroExistingResidents()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out Material source, out Material sidecar);
            renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline = RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;
            int generation = RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            var branch = new GameObject("Unrelated LOD Branch");
            SceneManager.MoveGameObjectToScene(branch, m_TestScene);
            m_Objects.Add(branch);
            branch.AddComponent<Omni.Logical.Transform>();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics, Is.EqualTo(baseline), "新しい枝");
            branch.SetActive(false);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            branch.SetActive(true);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Object.DestroyImmediate(branch);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics, Is.EqualTo(baseline), "別枝の lifecycle");
            Assert.That(RadialSceneBatchRendererService.BackendGenerationForDiagnostics, Is.EqualTo(generation));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>親替えしたresidentだけを更新し、その後は新しい親の変更を追跡します。</summary>
        [Test]
        public void HierarchyChange_Reparent_RefreshesOnlyAffectedDependencies()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out Material source, out Material sidecar);
            var firstParentObject = new GameObject("Old Logical Parent");
            var secondParentObject = new GameObject("New Logical Parent");
            SceneManager.MoveGameObjectToScene(firstParentObject, m_TestScene);
            SceneManager.MoveGameObjectToScene(secondParentObject, m_TestScene);
            m_Objects.Add(firstParentObject);
            m_Objects.Add(secondParentObject);
            var firstParent = firstParentObject.AddComponent<Omni.Logical.Transform>();
            var secondParent = secondParentObject.AddComponent<Omni.Logical.Transform>();
            renderer.transform.SetParent(firstParentObject.transform, false);
            renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            MeshRenderer unrelated = CreateRendererSharing(renderer, "Unrelated Logical Resident");
            unrelated.gameObject.AddComponent<Omni.Logical.Transform>();
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline = RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;
            int generation = RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            renderer.transform.SetParent(secondParentObject.transform, false);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics, Is.EqualTo(baseline + 1), "親替えした対象のみ");
            firstParent.LocalScale = Vector("2", "2", "2");
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics, Is.EqualTo(baseline + 1), "旧親への依存を解放");
            secondParent.LocalScale = Vector("3", "2", "1");
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics, Is.EqualTo(baseline + 2), "新親への依存を登録");
            Assert.That(Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose), Is.True);
            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(Omni.Logical.Position3.Zero, in pose,
                out Omni.Rendering.Radial.DrawTransform expected), Is.True);
            Assert.That(RadialSceneBatchRendererService.FirstResidentRadialBasisRow0ForDiagnostics, Is.EqualTo(expected.BasisRow0));
            Assert.That(RadialSceneBatchRendererService.BackendGenerationForDiagnostics, Is.EqualTo(generation));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// residentの祖先(Rendererを持たない中間の枝)を親替えしても、その下のresidentだけを更新します。
        /// 親子変更の通知は、変わった枝の下のRendererからresidentを引く(全residentを調べない)ので、子孫を取りこぼさないことを確かめます。
        /// </summary>
        [Test]
        public void HierarchyChange_ReparentAncestor_RefreshesDescendantResidentOnly()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out Material source, out Material sidecar);
            var firstParentObject = new GameObject("Old Logical Parent");
            var secondParentObject = new GameObject("New Logical Parent");
            var branchObject = new GameObject("Intermediate Logical Branch");
            SceneManager.MoveGameObjectToScene(firstParentObject, m_TestScene);
            SceneManager.MoveGameObjectToScene(secondParentObject, m_TestScene);
            SceneManager.MoveGameObjectToScene(branchObject, m_TestScene);
            m_Objects.Add(firstParentObject);
            m_Objects.Add(secondParentObject);
            m_Objects.Add(branchObject);
            firstParentObject.AddComponent<Omni.Logical.Transform>();
            var secondParent = secondParentObject.AddComponent<Omni.Logical.Transform>();
            branchObject.AddComponent<Omni.Logical.Transform>();
            branchObject.transform.SetParent(firstParentObject.transform, false);
            renderer.transform.SetParent(branchObject.transform, false);
            renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            MeshRenderer unrelated = CreateRendererSharing(renderer, "Unrelated Logical Resident");
            unrelated.gameObject.AddComponent<Omni.Logical.Transform>();
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            int baseline = RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;
            int generation = RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            branchObject.transform.SetParent(secondParentObject.transform, false);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics, Is.EqualTo(baseline + 1), "親替えした枝の下のresidentだけ");
            secondParent.LocalScale = Vector("3", "2", "1");
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics, Is.EqualTo(baseline + 2), "新しい祖先への依存を登録");
            Assert.That(Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose), Is.True);
            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(Omni.Logical.Position3.Zero, in pose,
                out Omni.Rendering.Radial.DrawTransform expected), Is.True);
            Assert.That(RadialSceneBatchRendererService.FirstResidentRadialBasisRow0ForDiagnostics, Is.EqualTo(expected.BasisRow0));
            Assert.That(RadialSceneBatchRendererService.BackendGenerationForDiagnostics, Is.EqualTo(generation));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>カメラ相対位置だけを更新しても、巨大座標の微小差と更新済み基底を保持します。</summary>
        [Test]
        public void CameraRelativeUpload_PreservesPrecisionAndUpdatedBasis()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out Material source, out Material sidecar);
            var logical = renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("1000000000000000000000000.125", "2", "3");
            logical.LocalScale = Vector("3", "-2", "1");
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(renderer,
                out RadialSceneResidentHandle handle), Is.True);
            var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            object backend = typeof(RadialSceneBatchRendererService).GetField("s_Backend", flags).GetValue(null);
            flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var relative = (Unity.Collections.NativeArray<Vector4>)backend.GetType().GetField("m_CameraRelativeTransformRelative", flags).GetValue(backend);
            var exponents = (Unity.Collections.NativeArray<Vector4>)backend.GetType().GetField("m_CameraRelativeTransformExponents", flags).GetValue(backend);
            var layout = (RadialSceneBatchGpuLayout)backend.GetType().GetField("m_Layout", flags).GetValue(backend);
            var upload = backend.GetType().GetMethod("TryUploadCameraRelativeTransforms", flags);
            for (int step = 0; step < 3; step++)
            {
                var center = new Omni.Logical.Position3(Vector("1000000000000000000000000.115", "2", "3"));
                if (step == 1)
                {
                    center = new Omni.Logical.Position3(Vector("1000000000000000000000000.105", "2", "3"));
                }
                if (step == 2)
                {
                    logical.LocalScale = Vector("-4", "5", "6");
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                }
                Assert.That(upload.Invoke(backend, new object[] { 1, center }), Is.EqualTo(true));
                Assert.That(Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose), Is.True);
                Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(center, pose,
                    out Omni.Rendering.Radial.DrawTransform expected), Is.True);
                int index = layout.InstanceCapacity + handle.Slot;
                Vector4 position = relative[index];
                Assert.That(position, Is.EqualTo(new Vector4(expected.RelativePositionMantissa.x,
                    expected.RelativePositionMantissa.y, expected.RelativePositionMantissa.z, 0)));
                Assert.That(exponents[index], Is.EqualTo(new Vector4(expected.RelativePositionExponent,
                    expected.BasisExponent, 0, 1)));
                double expectedDistance = 0.01;
                if (step == 1) expectedDistance = 0.02;
                Assert.That(position.x * System.Math.Pow(2, exponents[index].x),
                    Is.EqualTo(expectedDistance).Within(0.000001), "絶対float化する前に差分を保持");
            }
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>固定カメラでは変更した1件だけを送り、絶対floatで同じ値になる1mm移動も失いません。</summary>
        [Test]
        public void CameraResidentDelta_UpdatesOnlyChangedTargetsForAllActiveCameras()
        {
            CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
            var logical = first.gameObject.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("1000000000000000000000000.125", "2", "3");
            MeshRenderer second = CreateRendererSharing(first, "Unchanged Logical");
            second.gameObject.AddComponent<Omni.Logical.Transform>().LocalPosition =
                Vector("1000000000000000000000000.225", "2", "3");
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            var backend = CameraTestBackend();
            var centerA = new Omni.Logical.Position3(Vector("1000000000000000000000000.115", "2", "3"));
            var centerB = new Omni.Logical.Position3(Vector("1000000000000000000000000.105", "2", "3"));
            Camera cameraA = CreateCameraForResidentTest();
            Camera cameraB = CreateCameraForResidentTest();
            Camera cameraC = CreateCameraForResidentTest();
            int slotA = PublishCameraForResidentTest(backend, cameraA, centerA, true);
            int slotB = PublishCameraForResidentTest(backend, cameraB, centerB, true);
            int slotC = PublishCameraForResidentTest(backend, cameraC, Omni.Logical.Position3.Zero, false);
            long baseline = backend.CameraRelativeTransformUploadBytes;
            logical.LocalPosition = Vector("1000000000000000000000000.126", "2", "3");
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(backend.CameraRelativeTransformUploadBytes - baseline, Is.EqualTo(3 * ResidentUploadBytes),
                "3カメラへ変更1件ずつ送る。無関係なresidentを再送しない");
            AssertCameraResidentPosition(backend, first, slotA, centerA);
            AssertCameraResidentPosition(backend, first, slotB, centerB);
            AssertCameraResidentPosition(backend, first, slotC, Omni.Logical.Position3.Zero);
            AssertCameraResidentPosition(backend, second, slotA, centerA);
            baseline = backend.CameraRelativeTransformUploadBytes;
            logical.LocalScale = Vector("-4", "5", "6");
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(backend.CameraRelativeTransformUploadBytes - baseline, Is.EqualTo(3 * ResidentUploadBytes));
            AssertCameraResidentPosition(backend, first, slotA, centerA);
            baseline = backend.CameraRelativeTransformUploadBytes;
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(backend.CameraRelativeTransformUploadBytes, Is.EqualTo(baseline));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// Update後に変わったLogical姿勢を、同じフレームのcamera packet公開前にcommitします。
        /// EarthToMoonの高速移動体を前フレーム姿勢のまま描画しないための回帰です。
        /// </summary>
        [Test]
        public void CameraPacketPublish_LateLogicalPoseChange_CommitsBeforeCameraRelativeEncoding()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out Material source, out Material sidecar);
            Omni.Logical.Transform logical =
                renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("100", "2", "3");
            MeshRenderer native = CreateRendererSharing(renderer, "Late Native Transform");
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchBackend backend = CameraTestBackend();
            Camera camera = CreateCameraForResidentTest();
            var center = new Omni.Logical.Position3(Vector("90", "2", "3"));
            int slot = PublishCameraForResidentTest(backend, camera, center, true);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    native,
                    out RadialSceneResidentHandle nativeHandle),
                Is.True);
            var objectToWorld =
                CameraBackendField<Unity.Collections.NativeArray<RadialPackedMatrix>>(
                    backend,
                    "m_ObjectToWorld");
            RadialPackedMatrix nativeBeforeLateUpdate = objectToWorld[nativeHandle.Slot];
            int baseline =
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;

            logical.LocalPosition = Vector("101", "2", "3");
            native.transform.localPosition = new Vector3(4, 5, 6);
            PublishCameraThroughServiceForResidentTest(camera, center, true);

            Assert.That(
                RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics,
                Is.EqualTo(baseline + 1),
                "描画直前に保留中のLogical姿勢を対象residentだけ再解決する");
            AssertCameraResidentPosition(backend, renderer, slot, center);
            Assert.That(
                objectToWorld[nativeHandle.Slot],
                Is.EqualTo(nativeBeforeLateUpdate),
                "描画直前flushではNative Transform全件比較を重ねない");

            RadialSceneBatchRendererService.ProcessPendingChanges();
            RadialPackedMatrix expectedNative =
                RadialPackedMatrix.FromMatrix(native.transform.localToWorldMatrix);
            Assert.That(
                objectToWorld[nativeHandle.Slot],
                Is.EqualTo(expectedNative),
                "Native Transformは通常のservice tickで更新する");
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>月面の追加だけをcameraへ公開し、削除・slot再利用でも旧世代の位置を復活させません。</summary>
        [Test]
        public void CameraResidentDelta_MembershipAdditionRemovalAndReusePreserveExistingData()
        {
            CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
            first.gameObject.AddComponent<Omni.Logical.Transform>().LocalPosition = Vector("100", "2", "3");
            MeshRenderer second = CreateRendererSharing(first, "Existing Logical");
            second.gameObject.AddComponent<Omni.Logical.Transform>().LocalPosition = Vector("200", "2", "3");
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            var backend = CameraTestBackend();
            var center = new Omni.Logical.Position3(Vector("90", "2", "3"));
            Camera camera = CreateCameraForResidentTest();
            int slot = PublishCameraForResidentTest(backend, camera, center, true);
            long baseline = backend.CameraRelativeTransformUploadBytes;
            MeshRenderer added = CreateRendererSharing(first, "Added Logical");
            added.gameObject.AddComponent<Omni.Logical.Transform>().LocalPosition = Vector("300", "2", "3");
            var handle = RadialBatchRendererRegistry.Register(added);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(CameraTestBackend(), Is.SameAs(backend));
            Assert.That(backend.CameraRelativeTransformUploadBytes - baseline, Is.EqualTo(ResidentUploadBytes));
            AssertCameraResidentPosition(backend, added, slot, center);
            AssertCameraResidentPosition(backend, first, slot, center);
            RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(added, out var oldResident);
            baseline = backend.CameraRelativeTransformUploadBytes;
            Assert.That(RadialBatchRendererRegistry.Unregister(handle), Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(backend.CameraRelativeTransformUploadBytes, Is.EqualTo(baseline), "削除は既存の位置を変えない");
            var relative = CameraBackendField<Unity.Collections.NativeArray<Vector4>>(backend, "m_CameraRelativeTransformRelative");
            int capacity = CameraBackendField<RadialSceneBatchGpuLayout>(backend, "m_Layout").InstanceCapacity;
            Assert.That(relative[slot * capacity + oldResident.Slot], Is.EqualTo(Vector4.zero));
            MeshRenderer native = CreateRendererSharing(first, "Native Replacement");
            var nativeHandle = RadialBatchRendererRegistry.Register(native);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(backend.CameraRelativeTransformUploadBytes, Is.EqualTo(baseline), "Native対象へLogical位置を送らない");
            Assert.That(RadialBatchRendererRegistry.Unregister(nativeHandle), Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            added.GetComponent<Omni.Logical.Transform>().LocalPosition = Vector("400", "2", "3");
            handle = RadialBatchRendererRegistry.Register(added);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            AssertCameraResidentPosition(backend, added, slot, center);
            Assert.That(backend.CameraRelativeTransformUploadBytes - baseline, Is.EqualTo(ResidentUploadBytes));
            Assert.That(RadialBatchRendererRegistry.Unregister(handle), Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>世代遅れ・カメラ移動・相対/絶対の切替では必要な全データを再生成します。</summary>
        [Test]
        public void CameraResidentDelta_StaleCameraAndChangedOriginRequireFullRefresh()
        {
            CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
            var logical = first.gameObject.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("100", "2", "3");
            CreateRendererSharing(first, "Second Logical").gameObject.AddComponent<Omni.Logical.Transform>();
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            var backend = CameraTestBackend();
            Camera cameraA = CreateCameraForResidentTest(), cameraB = CreateCameraForResidentTest();
            var center = new Omni.Logical.Position3(Vector("90", "2", "3"));
            int slotA = PublishCameraForResidentTest(backend, cameraA, center, true);
            int slotB = PublishCameraForResidentTest(backend, cameraB, center, true);
            // 意図的な古いcache世代を注入し、差分だけでは復旧できない条件を固定します。
            CameraBackendField<int[]>(backend, "m_CameraRelativeTransformVersions")[slotA] = -1;
            long baseline = backend.CameraRelativeTransformUploadBytes;
            logical.LocalPosition = Vector("101", "2", "3");
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(backend.CameraRelativeTransformUploadBytes - baseline, Is.EqualTo(3 * ResidentUploadBytes));
            AssertCameraResidentPosition(backend, first, slotA, center);
            AssertCameraResidentPosition(backend, first, slotB, center);
            baseline = backend.CameraRelativeTransformUploadBytes;
            center = new Omni.Logical.Position3(Vector("91", "2", "3"));
            PublishCameraForResidentTest(backend, cameraA, center, true);
            Assert.That(backend.CameraRelativeTransformUploadBytes - baseline, Is.EqualTo(2 * (ResidentUploadBytes - 16)));
            AssertCameraResidentPosition(backend, first, slotA, center);
            AssertGpuExponent();
            // The first relative X crosses the power-of-two boundary from 10 to 7.
            baseline = backend.CameraRelativeTransformUploadBytes;
            center = new Omni.Logical.Position3(Vector("94", "2", "3"));
            PublishCameraForResidentTest(backend, cameraA, center, true);
            Assert.That(backend.CameraRelativeTransformUploadBytes - baseline, Is.EqualTo(2 * ResidentUploadBytes));
            AssertCameraResidentPosition(backend, first, slotA, center);
            AssertGpuExponent();
            baseline = backend.CameraRelativeTransformUploadBytes;
            PublishCameraForResidentTest(backend, cameraA, Omni.Logical.Position3.Zero, false);
            Assert.That(backend.CameraRelativeTransformUploadBytes - baseline, Is.EqualTo(2 * ResidentUploadBytes));
            AssertCameraResidentPosition(backend, first, slotA, Omni.Logical.Position3.Zero);
            LogAssert.NoUnexpectedReceived();

            void AssertGpuExponent()
            {
                Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(first, out var handle), Is.True);
                Assert.That(Omni.Logical.RenderPose.TryResolve(first.transform, out var pose), Is.True);
                Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(center, pose, out var expected), Is.True);
                var buffer = CameraBackendField<GraphicsBuffer>(backend, "m_Buffer");
                var layout = CameraBackendField<RadialSceneBatchGpuLayout>(backend, "m_Layout");
                var words = new float[4];
                buffer.GetData(words, 0, layout.GetCameraRelativeTransformExponentsOffset(slotA) / 4 + handle.Slot * 4, 4);
                Assert.That(new Vector4(words[0],words[1],words[2],words[3]),
                    Is.EqualTo(new Vector4(expected.RelativePositionExponent,expected.BasisExponent,0,1)));
            }
        }

        /// <summary>位置だけの移動で基底を使い回しても、GPUの値は毎回作り直した値とビット単位で一致します。</summary>
        [Test]
        public void UpdateResidentData_PositionOnlyMove_KeepsBasisIdenticalToFreshEncoding()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out Material source, out Material sidecar);
            Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(renderer.gameObject);
            logical.LocalPosition = Vector("1", "2", "3");
            logical.LocalScale = Vector("-3", "0.5", "7");
            logical.LocalRotation = Rotation(9f, 31f, -7f);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            AssertGpuMatchesFreshEncoding(renderer, "構築直後");

            Step("位置だけ", () => logical.LocalPosition = Vector("1000000000000000000000000.125", "-2", "3"));
            Step("基底と位置を同時", () =>
            {
                logical.LocalRotation = Rotation(-13f, 47f, 21f);
                logical.LocalScale = Vector("4", "-5", "0.001");
                logical.LocalPosition = Vector("5", "6", "7");
            });
            Step("基底を変えた直後の位置だけ", () => logical.LocalPosition = Vector("-8", "6", "7"));
            Step("floatでは見えない基底の変化", () => logical.LocalScale = Vector("4.0000000000000000000000001", "-5", "0.001"));
            Step("その後の位置だけ", () => logical.LocalPosition = Vector("9", "6", "7"));

            // 番号を再利用した物へ、前の持ち主の基底が残らないこと。
            MeshRenderer old = CreateRendererSharing(renderer, "Old Slot Owner");
            Omni.Logical.Transform.AddTo(old.gameObject).LocalScale = Vector("11", "12", "13");
            RadialBatchInstanceHandle oldRuntime = RadialBatchRendererRegistry.Register(old);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(old, out var oldHandle), Is.True);
            Assert.That(RadialBatchRendererRegistry.Unregister(oldRuntime), Is.True);
            Object.DestroyImmediate(old.gameObject);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            MeshRenderer reused = CreateRendererSharing(renderer, "New Slot Owner");
            Omni.Logical.Transform reusedLogical = Omni.Logical.Transform.AddTo(reused.gameObject);
            reusedLogical.LocalScale = Vector("2", "-3", "5");
            RadialBatchInstanceHandle runtime = RadialBatchRendererRegistry.Register(reused);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(reused, out var newHandle), Is.True);
            Assert.That(newHandle.Slot, Is.EqualTo(oldHandle.Slot), "番号の再利用を実際に通す");
            reusedLogical.LocalPosition = Vector("21", "22", "23");
            RadialSceneBatchRendererService.ProcessPendingChanges();
            AssertGpuMatchesFreshEncoding(reused, "番号の再利用後の位置だけ");
            AssertGpuMatchesFreshEncoding(renderer, "動かしていない物");
            Assert.That(RadialBatchRendererRegistry.Unregister(runtime), Is.True);
            LogAssert.NoUnexpectedReceived();

            void Step(string label, System.Action change)
            {
                change();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                AssertGpuMatchesFreshEncoding(renderer, label);
            }

            static Omni.Logical.Quaternion Rotation(float x, float y, float z)
            {
                Quaternion q = Quaternion.Euler(x, y, z);
                Assert.That(Omni.Logical.Quaternion.TryFromFloat4(q.x, q.y, q.z, q.w, out var result), Is.True);
                return result;
            }
        }

        private static void AssertGpuMatchesFreshEncoding(MeshRenderer renderer, string label)
        {
            RadialSceneBatchBackend backend = CameraTestBackend();
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(renderer, out var handle), Is.True);
            Assert.That(Omni.Logical.RenderPose.TryResolve(renderer.transform, out var pose), Is.True);
            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(
                Omni.Logical.Position3.Zero, in pose, out var expected), Is.True);
            var layout = CameraBackendField<RadialSceneBatchGpuLayout>(backend, "m_Layout");
            var buffer = CameraBackendField<GraphicsBuffer>(backend, "m_Buffer");
            var words = new float[buffer.count * buffer.stride / sizeof(float)];
            buffer.GetData(words);
            Vector3 p = expected.RelativePositionMantissa;
            Check("position", layout.RadialTransformRelativeOffset, new Vector4(p.x, p.y, p.z, 0f));
            Check("exponents", layout.RadialTransformExponentsOffset, new Vector4(
                expected.RelativePositionExponent, expected.BasisExponent, 0f, expected.PrecisionGuaranteed ? 1f : 0f));
            Check("basis0", layout.RadialBasisRow0Offset, expected.BasisRow0);
            Check("basis1", layout.RadialBasisRow1Offset, expected.BasisRow1);
            Check("basis2", layout.RadialBasisRow2Offset, expected.BasisRow2);
            Check("normal0", layout.RadialNormalRow0Offset, expected.NormalRow0);
            Check("normal1", layout.RadialNormalRow1Offset, expected.NormalRow1);
            Check("normal2", layout.RadialNormalRow2Offset, expected.NormalRow2);

            void Check(string name, int offset, Vector4 want)
            {
                for (int i = 0; i < 4; i++)
                    Assert.That(System.BitConverter.SingleToInt32Bits(words[offset / 4 + 4 * handle.Slot + i]),
                        Is.EqualTo(System.BitConverter.SingleToInt32Bits(want[i])), $"{label}: {name}[{i}]");
            }
        }

        /// <summary>Editor限定で非連続slotの変更と追加後のGPU実バッファを正本と比較します。</summary>
        [Test]
        public void CameraResidentDelta_GpuRangesMatchEveryCameraAndUnchangedGap()
        {
            CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
            var renderers = new List<MeshRenderer> { first };
            for (int index = 1; index < 5; index++)
            {
                renderers.Add(CreateRendererSharing(first, "Sparse Resident " + index));
            }
            for (int index = 0; index < renderers.Count; index++)
            {
                renderers[index].gameObject.AddComponent<Omni.Logical.Transform>().LocalPosition =
                    Vector((100 + index).ToString(), "2", "3");
            }
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            var backend = CameraTestBackend();
            var centers = new[] { new Omni.Logical.Position3(Vector("90", "2", "3")),
                new Omni.Logical.Position3(Vector("99", "2", "3")) };
            int[] slots = {
                PublishCameraForResidentTest(backend, CreateCameraForResidentTest(), centers[0], true),
                PublishCameraForResidentTest(backend, CreateCameraForResidentTest(), centers[1], true)
            };
            long baseline = backend.CameraRelativeTransformUploadBytes;
            for (int index = 0; index < 5; index += 2)
            {
                var logical = renderers[index].GetComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector((100 + index).ToString() + ".001", "2", "3");
                logical.LocalScale = Vector("-4", "5", "6");
            }
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(backend.CameraRelativeTransformUploadBytes - baseline, Is.EqualTo(3 * 2 * ResidentUploadBytes));
            MeshRenderer added = CreateRendererSharing(first, "New GPU Resident");
            added.gameObject.AddComponent<Omni.Logical.Transform>().LocalPosition = Vector("105.25", "2", "3");
            var registered = RadialBatchRendererRegistry.Register(added);
            try
            {
                RadialSceneBatchRendererService.ProcessPendingChanges();
                renderers.Add(added);
                Assert.That(backend.CameraRelativeTransformUploadBytes - baseline, Is.EqualTo(4 * 2 * ResidentUploadBytes));
                var buffer = CameraBackendField<GraphicsBuffer>(backend, "m_Buffer");
                var layout = CameraBackendField<RadialSceneBatchGpuLayout>(backend, "m_Layout");
                // 一時manifestを所有する同期テスト区間内で実GPUデータを確認します。
                // Editorの自動sidecar生成へ一時材質を渡さず、ログの無視・自動生成の無効化はしません。
                // このassemblyはEditor限定です。本番地形生成/WebGPUへ同期読み戻しを要求しません。
                var words = new float[checked(buffer.count * buffer.stride / sizeof(float))];
                buffer.GetData(words);
                for (int camera = 0; camera < slots.Length; camera++)
                {
                    foreach (MeshRenderer renderer in renderers)
                    {
                        Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(renderer, out var handle), Is.True);
                        Assert.That(Omni.Logical.RenderPose.TryResolve(renderer.transform, out var pose), Is.True);
                        Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(centers[camera], pose, out var expected), Is.True);
                        int p = layout.GetCameraRelativeTransformRelativeOffset(slots[camera]) / 4 + handle.Slot * 4;
                        int e = layout.GetCameraRelativeTransformExponentsOffset(slots[camera]) / 4 + handle.Slot * 4;
                        Assert.That(new Vector4(words[p], words[p + 1], words[p + 2], words[p + 3]),
                            Is.EqualTo(new Vector4(expected.RelativePositionMantissa.x, expected.RelativePositionMantissa.y,
                                expected.RelativePositionMantissa.z, 0)));
                        Assert.That(new Vector4(words[e], words[e + 1], words[e + 2], words[e + 3]),
                            Is.EqualTo(new Vector4(expected.RelativePositionExponent, expected.BasisExponent, 0, 1)));
                    }
                }
            }
            finally
            {
                RadialBatchRendererRegistry.Unregister(registered);
            }
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 標準の物体とLogicalの物体が混在したまま、容量の上限での入替、容量拡張によるbackend交代、
        /// 拡張後の番号再利用を行い、2台のカメラのGPUバッファ全slotを独立した計算と照合します。
        /// </summary>
        [Test]
        public void CameraResidentDelta_MixedCapacityBoundaryAndRebuildMatchIndependentReference()
        {
            CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
            var logical = new List<MeshRenderer>();
            var native = new List<MeshRenderer>();
            int created = 0;
            MeshRenderer Add(bool isLogical)
            {
                MeshRenderer target = created == 0
                    ? first
                    : CreateRendererSharing(first, "Capacity " + created);
                if (isLogical) PlaceForCapacityTest(target, created);
                (isLogical ? logical : native).Add(target);
                created++;
                return target;
            }

            // 予約番号0を除く255件で、最初の256件のpageをちょうど使い切る。
            for (int index = 0; index < 255; index++) Add(index % 15 != 7);
            var registrations = new Dictionary<MeshRenderer, RadialBatchInstanceHandle>();
            foreach (int index in new[] { 3, 64, 200, 230 })
                registrations.Add(logical[index], RadialBatchRendererRegistry.Register(logical[index]));
            foreach (int index in new[] { 2, 9 })
                registrations.Add(native[index], RadialBatchRendererRegistry.Register(native[index]));
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            var initial = CameraTestBackend();
            Assert.That(CameraBackendField<RadialSceneBatchGpuLayout>(initial, "m_Layout").InstanceCapacity,
                Is.EqualTo(256));
            Camera a = CreateCameraForResidentTest(), b = CreateCameraForResidentTest();
            void Check(RadialSceneBatchBackend backend, string originA, string originB) =>
                AssertTwoCamerasMatchReference(backend, a, b, originA, originB, logical, native);

            Check(initial, "1000000000000000000000090", "1000000000000000000000155.5");

            // 満杯のまま、両方の種類を同じ更新の中で外して足す。空いた番号を新しい世代が使う。
            var removed = new List<RadialSceneResidentHandle>();
            var added = new List<MeshRenderer>();
            foreach (var pair in new List<KeyValuePair<MeshRenderer, RadialBatchInstanceHandle>>(registrations))
            {
                Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    pair.Key, out RadialSceneResidentHandle handle), Is.True);
                removed.Add(handle);
                bool wasLogical = logical.Remove(pair.Key);
                if (!wasLogical) native.Remove(pair.Key);
                MeshRenderer replacement = Add(wasLogical);
                added.Add(replacement);
                registrations.Remove(pair.Key);
                registrations.Add(replacement, RadialBatchRendererRegistry.Register(replacement));
                Assert.That(RadialBatchRendererRegistry.Unregister(pair.Value), Is.True);
            }
            RadialSceneBatchRendererService.ProcessPendingChanges();
            var reused = new HashSet<int>();
            foreach (MeshRenderer target in added)
            {
                Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    target, out RadialSceneResidentHandle handle), Is.True);
                var old = removed.Find(item => item.Slot == handle.Slot);
                Assert.That(old.Slot, Is.EqualTo(handle.Slot).And.GreaterThan(0));
                Assert.That(old.Generation, Is.Not.EqualTo(handle.Generation));
                Assert.That(reused.Add(handle.Slot), Is.True);
            }
            Assert.That(reused.Count, Is.EqualTo(removed.Count));
            Check(initial, "1000000000000000000000130", "-170");

            // 256件目で容量を超え、backendが交代する。続く追加で並行処理の件数へ広げる。
            var kept = new Dictionary<MeshRenderer, RadialSceneResidentHandle>();
            foreach (MeshRenderer target in logical)
            {
                Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    target, out RadialSceneResidentHandle handle), Is.True);
                kept.Add(target, handle);
            }
            MeshRenderer overflow = Add(true);
            registrations.Add(overflow, RadialBatchRendererRegistry.Register(overflow));
            RadialSceneBatchRendererService.ProcessPendingChanges();
            var expanded = CameraTestBackend();
            Assert.That(expanded, Is.Not.SameAs(initial));
            Assert.That(CameraBackendField<RadialSceneBatchGpuLayout>(expanded, "m_Layout").InstanceCapacity,
                Is.GreaterThan(256));
            Assert.That(CameraBackendField<Unity.Collections.NativeArray<Vector4>>(
                initial, "m_CameraRelativeTransformRelative").IsCreated, Is.False, "旧backendの配列を残さない");
            Assert.That(CameraBackendField<GraphicsBuffer>(initial, "m_Buffer"), Is.Null);
            foreach (var pair in kept)
            {
                Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    pair.Key, out RadialSceneResidentHandle handle), Is.True);
                Assert.That(handle, Is.EqualTo(pair.Value));
            }
            Check(expanded, "-70", "1000000000000000000001020");
            for (int index = 0; index < 90; index++)
            {
                MeshRenderer target = Add(index % 15 != 7);
                registrations.Add(target, RadialBatchRendererRegistry.Register(target));
            }
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(logical.Count, Is.GreaterThan(256));
            Check(expanded, "-105", "15");

            // 拡張後のbackendで、先に足した物を外して番号を再利用する。
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                overflow, out RadialSceneResidentHandle overflowHandle), Is.True);
            Assert.That(RadialBatchRendererRegistry.Unregister(registrations[overflow]), Is.True);
            registrations.Remove(overflow);
            logical.Remove(overflow);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Check(expanded, "250", "99");
            MeshRenderer last = Add(true);
            registrations.Add(last, RadialBatchRendererRegistry.Register(last));
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                last, out RadialSceneResidentHandle lastHandle), Is.True);
            Assert.That(lastHandle.Slot, Is.EqualTo(overflowHandle.Slot));
            Assert.That(lastHandle.Generation, Is.Not.EqualTo(overflowHandle.Generation));
            // 公開済みのカメラのまま基底と位置を全件変え、差分更新だけで一致することも確かめる。
            for (int index = 0; index < logical.Count; index++)
                PlaceForCapacityTest(logical[index], index + 1000);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Check(expanded, "250", "99");
            Check(expanded, "251.000001", "99");
            foreach (RadialBatchInstanceHandle handle in registrations.Values)
                Assert.That(RadialBatchRendererRegistry.Unregister(handle), Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 標準の物体が大半の状態から、Logicalの割合が増減しても、全slotが独立した計算と一致します。
        /// 少数のときは常駐一覧、多数のときは全slotの走査で計算するため、その境目を両方向にまたぎます。
        /// </summary>
        [Test]
        public void CameraResidentDelta_SparseLogicalAmongNativeMatchesIndependentReference()
        {
            CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
            var logical = new List<MeshRenderer>();
            var native = new List<MeshRenderer> { first };
            for (int index = 1; index < 150; index++)
            {
                MeshRenderer target = CreateRendererSharing(first, "Sparse " + index);
                bool isLogical = index % 50 == 3;
                if (isLogical) PlaceForCapacityTest(target, index);
                (isLogical ? logical : native).Add(target);
            }
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            var backend = CameraTestBackend();
            Assert.That(CameraBackendField<RadialSceneBatchGpuLayout>(backend, "m_Layout").InstanceCapacity,
                Is.EqualTo(256));
            Camera a = CreateCameraForResidentTest(), b = CreateCameraForResidentTest();
            Assert.That(logical.Count, Is.EqualTo(3));
            AssertTwoCamerasMatchReference(backend, a, b, "1000000000000000000000090", "7", logical, native);

            var registrations = new List<RadialBatchInstanceHandle>();
            for (int index = 0; index < 61; index++)
            {
                MeshRenderer target = CreateRendererSharing(first, "Dense " + index);
                PlaceForCapacityTest(target, 400 + index);
                logical.Add(target);
                registrations.Add(RadialBatchRendererRegistry.Register(target));
                // 63件、64件の両側で確かめる。256の4分の1が境目。
                if (index < 59) continue;
                RadialSceneBatchRendererService.ProcessPendingChanges();
                AssertTwoCamerasMatchReference(backend, a, b, (300 + index) + ".5", "-9", logical, native);
            }
            Assert.That(logical.Count, Is.EqualTo(64));

            for (int index = 0; index < 20; index++)
            {
                Assert.That(RadialBatchRendererRegistry.Unregister(registrations[index]), Is.True);
                logical.RemoveAt(3);
            }
            RadialSceneBatchRendererService.ProcessPendingChanges();
            AssertTwoCamerasMatchReference(backend, a, b, "-250", "31", logical, native);
            for (int index = 20; index < registrations.Count; index++)
                Assert.That(RadialBatchRendererRegistry.Unregister(registrations[index]), Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>2台のカメラへ公開し、それぞれの全slotを照合します。計算をBurstが実行したことも確かめます。</summary>
        private void AssertTwoCamerasMatchReference(RadialSceneBatchBackend backend, Camera a, Camera b,
            string originA, string originB, List<MeshRenderer> logical, List<MeshRenderer> native)
        {
            Assert.That(CameraTestBackend(), Is.SameAs(backend));
            Assert.That(backend.ResidentCount, Is.EqualTo(logical.Count));
            var centers = new[] { new Omni.Logical.Position3(Vector(originA, "2", "3")),
                new Omni.Logical.Position3(Vector(originB, "-5", "0.25")) };
            // 初回の非同期コンパイル中は通常のC#で動くため、ここだけ完了を待つ。
            bool synchronous = Unity.Burst.BurstCompiler.Options.EnableBurstCompileSynchronously;
            Unity.Burst.BurstCompiler.Options.EnableBurstCompileSynchronously = true;
            int[] slots;
            try
            {
                slots = new[] { PublishCameraForResidentTest(backend, a, centers[0], true),
                    PublishCameraForResidentTest(backend, b, centers[1], true) };
            }
            finally { Unity.Burst.BurstCompiler.Options.EnableBurstCompileSynchronously = synchronous; }
            Assert.That(slots[0], Is.Not.EqualTo(slots[1]));
            for (int camera = 0; camera < 2; camera++)
                AssertCameraSlotMatchesReference(backend, slots[camera], centers[camera], logical, native);
            if (Unity.Burst.BurstCompiler.IsEnabled)
                Assert.That(backend.LastCameraRelativeJobUsedBurst, Is.True, "Burstで計算していない");
        }

        private static void PlaceForCapacityTest(MeshRenderer target, int seed)
        {
            string Text(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var logical = Omni.Logical.Transform.AddTo(target.gameObject);
            // 巨大な絶対座標と原点付近を混ぜ、早すぎるfloat化も検出する。
            logical.LocalPosition = Vector(
                (seed % 3 == 0 ? "1000000000000000000000" : "") + (100 + seed) + ".125",
                Text(seed % 7 - 3), Text(-seed % 11));
            if (seed % 4 == 1) logical.LocalScale = Vector("-4", "0.5", Text(2 + seed % 5));
            if (seed % 5 == 2) logical.LocalScale = Vector("1000000", "3", "0.001");
        }

        private static void AssertCameraSlotMatchesReference(RadialSceneBatchBackend backend, int cameraSlot,
            Omni.Logical.Position3 center, List<MeshRenderer> logical, List<MeshRenderer> native)
        {
            var layout = CameraBackendField<RadialSceneBatchGpuLayout>(backend, "m_Layout");
            var buffer = CameraBackendField<GraphicsBuffer>(backend, "m_Buffer");
            int[] offsets = { layout.GetCameraRelativeTransformRelativeOffset(cameraSlot),
                layout.GetCameraRelativeTransformExponentsOffset(cameraSlot),
                layout.GetFacePlaneEyeObjectHighOffset(cameraSlot),
                layout.GetFacePlaneEyeObjectLowOffset(cameraSlot) };
            string[] names = { "m_CameraRelativeTransformRelative", "m_CameraRelativeTransformExponents",
                "m_CameraRelativeFacePlaneEyeHigh", "m_CameraRelativeFacePlaneEyeLow" };
            var encodeEye = System.Array.Find(
                typeof(Omni.Rendering.Radial.DrawTransform).Assembly
                    .GetType("Omni.Rendering.Radial.FacePlaneEyeObject", true)
                    .GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic),
                method => method.Name == "TryEncode" && method.GetParameters()[0].ParameterType ==
                    typeof(Omni.Logical.Matrix3x3).MakeByRefType());
            var expected = new Dictionary<int, Vector4[]>();
            foreach (MeshRenderer renderer in logical)
            {
                Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer, out var handle), Is.True);
                Assert.That(Omni.Logical.RenderPose.TryResolve(renderer.transform, out var pose), Is.True);
                Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(center, pose, out var transform), Is.True);
                Assert.That(pose.TryGetRelative(center, out var delta), Is.True);
                object[] eye = { pose.Basis, delta, null, null };
                Assert.That(encodeEye.Invoke(null, eye), Is.EqualTo(true));
                var high = (Vector4)eye[2];
                var low = (Vector4)eye[3];
                Vector3 mantissa = transform.RelativePositionMantissa;
                expected.Add(handle.Slot, new[] {
                    new Vector4(mantissa.x, mantissa.y, mantissa.z, 0f),
                    new Vector4(transform.RelativePositionExponent, transform.BasisExponent, 0f, 1f), high, low });
            }

            var nativeSlots = new HashSet<int>();
            foreach (MeshRenderer renderer in native)
            {
                Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    renderer, out var handle), Is.True);
                Assert.That(expected.ContainsKey(handle.Slot), Is.False);
                Assert.That(nativeSlots.Add(handle.Slot), Is.True);
            }

            var words = new uint[layout.InstanceCapacity * 4];
            int mismatches = 0;
            string firstMismatch = null;
            for (int array = 0; array < offsets.Length; array++)
            {
                buffer.GetData(words, 0, offsets[array] / sizeof(uint), words.Length);
                var mirror = CameraBackendField<Unity.Collections.NativeArray<Vector4>>(backend, names[array]);
                for (int slot = 0; slot < layout.InstanceCapacity; slot++)
                {
                    bool live = expected.TryGetValue(slot, out Vector4[] values);
                    Vector4 want = live ? values[array] : default;
                    Vector4 cpu = mirror[cameraSlot * layout.InstanceCapacity + slot];
                    for (int component = 0; component < 4; component++)
                    {
                        uint bits = unchecked((uint)System.BitConverter.SingleToInt32Bits(want[component]));
                        // 対象外のslotはCPU側が既定値のまま。GPUの空きslotは参照されず、消去の転送を行わない。
                        bool same = System.BitConverter.SingleToInt32Bits(cpu[component]) == unchecked((int)bits) &&
                            (!live || words[slot * 4 + component] == bits);
                        if (same) continue;
                        mismatches++;
                        firstMismatch ??= $"{names[array]} camera={cameraSlot} slot={slot} live={live} " +
                            $"component={component} cpu={cpu[component]:R} expected={want[component]:R}";
                    }
                }
            }
            Assert.That(mismatches, Is.Zero, firstMismatch);
        }

        /// <summary>地形パッチ数とsubmesh数に比例して同じ材質を再照合しません。</summary>
        [Test]
        public void MaterialBuildScope_SharedSubmeshesResolveOncePerBuild()
        {
            CreateRenderer(out MeshRenderer first, out MeshFilter filter, out Material source, out Material sidecar);
            filter.sharedMesh.subMeshCount = 3;
            for (int index = 0; index < 3; index++)
            {
                filter.sharedMesh.SetTriangles(new[] { 0, 1, 2 }, index);
            }
            first.sharedMaterials = new[] { source, source, source };
            for (int index = 1; index < 8; index++)
            {
                CreateRendererSharing(first, "Shared Material Resident " + index);
            }
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            var backend = CameraTestBackend();
            Assert.That(backend.BuildManifestResolutionCount, Is.EqualTo(1),
                "8 Renderer x 3 submeshでもmanifest照合は同じ材質について1回");
            AssertDrawMaterials(first, sidecar, 3);
            int before = backend.BuildManifestResolutionCount;
            CreateRendererSharing(first, "Added Shared Material");
            RadialSceneBatchRendererService.RequestPatch();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(CameraTestBackend(), Is.SameAs(backend));
            Assert.That(backend.BuildManifestResolutionCount - before, Is.EqualTo(1));
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(9));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>同じruntime Materialでも次の構築で名前/対応が変われば正本を再照合します。</summary>
        [Test]
        public void MaterialBuildScope_RuntimeCloneRenameReevaluatesNextPatch()
        {
            CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
            source.name = "Scoped Authoring A";
            var other = new Material(source) { name = "Scoped Authoring B" };
            var otherSidecar = new Material(sidecar) { name = "Scoped Sidecar B", enableInstancing = true };
            var runtime = new Material(source) { name = source.name + " (Omni Runtime)" };
            m_Objects.Add(other);m_Objects.Add(otherSidecar);m_Objects.Add(runtime);
            first.sharedMaterial = runtime;
            CreateRendererSharing(first, "Runtime Shared A");
            var manifest = CreateManifest(source, sidecar);
            var entry = new RadialBrgMaterialManifestEntry();
            entry.Initialize(other, otherSidecar, "other");
            manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry> { manifest.Entries[0], entry });
            SetManifest(manifest);
            ProcessBrgRebuild();
            var backend = CameraTestBackend();
            AssertDrawMaterials(first, sidecar, 1);
            int before = backend.BuildManifestResolutionCount;
            runtime.name = other.name + " (Omni Runtime)";
            MeshRenderer added = CreateRendererSharing(first, "Runtime Shared B");
            RadialSceneBatchRendererService.RequestPatch();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(CameraTestBackend(), Is.SameAs(backend));
            AssertDrawMaterials(first, otherSidecar, 1);
            AssertDrawMaterials(added, otherSidecar, 1);
            Assert.That(backend.BuildManifestResolutionCount - before, Is.EqualTo(1),
                "次の構築で古い成功値を流用せず、変更後の名前を1回照合する");
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 非永続の複製材質が持つruntime生成textureを、明示登録RendererのBRG用材質へ保持します。
        /// 静的sidecarの未設定textureへ置き換えると、描画側に生成済みtextureが届きません。
        /// </summary>
        [Test]
        public void RuntimeDetail_PreservesAtlasInDrawReference()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            Shader surfaceShader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Developer/Verification/Core/Shaders/RadialGlobalLit.shader");
            Assert.That(surfaceShader, Is.Not.Null);
            // BRG Shaderは追跡しない生成物なので、以前の生成が残っている前提にせず、ここで作ります。
            Assert.That(
                Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.TryEnsureBrgShader(
                    surfaceShader, out Shader generatedShader, out string generationReason),
                Is.True,
                generationReason);
            source.name = "MoonProcedural";
            source.shader = surfaceShader;
            source.enableInstancing = true;
            sidecar.shader = generatedShader;
            sidecar.enableInstancing = true;
            var atlas = new RenderTexture(
                4,
                4,
                0,
                RenderTextureFormat.ARGBHalf,
                RenderTextureReadWrite.Linear)
            {
                name = "Runtime planet albedo tiles",
                dimension = TextureDimension.Tex2DArray,
                volumeDepth = 2,
                hideFlags = HideFlags.DontSave,
            };
            Assert.That(atlas.Create(), Is.True);
            var runtime = new Material(source)
            {
                name = source.name + " Runtime Detail",
                hideFlags = HideFlags.DontSave,
                enableInstancing = true,
            };
            runtime.SetTexture("_PlanetAlbedoTiles", atlas);
            renderer.sharedMaterial = runtime;
            m_Objects.Add(runtime);
            m_Objects.Add(atlas);
            RadialBatchInstanceHandle registration =
                RadialBatchRendererRegistry.Register(renderer);
            try
            {
                SetManifest(CreateManifest(source, sidecar));
                ProcessBrgRebuild();

                Assert.That(
                    RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                        renderer,
                        out RadialSceneResidentHandle handle),
                    Is.True);
                var references = CameraBackendField<System.Collections.IEnumerable>(
                    CameraTestBackend(),
                    "m_DrawReferences");
                Material drawMaterial = null;
                foreach (object reference in references)
                {
                    System.Type type = reference.GetType();
                    if ((int)type.GetField("ResidentIndex").GetValue(reference) ==
                        handle.Slot)
                    {
                        drawMaterial =
                            (Material)type.GetField("Material").GetValue(reference);
                        break;
                    }
                }

                Assert.That(drawMaterial, Is.Not.Null);
                Assert.That(drawMaterial, Is.Not.SameAs(sidecar));
                Assert.That(drawMaterial.shader, Is.SameAs(generatedShader));
                Assert.That(
                    drawMaterial.GetTexture("_PlanetAlbedoTiles"),
                    Is.SameAs(atlas));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                RadialBatchRendererRegistry.Unregister(registration);
                atlas.Release();
            }
        }

        /// <summary>共有runtime材質の照合失敗を共有しても、Renderer固有の正本選択は混ぜません。</summary>
        [Test]
        public void MaterialBuildScope_AuthoringFallbackRemainsRendererSpecific()
        {
            CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
            var other = new Material(source) { name = "Different Authoring" };
            var otherSidecar = new Material(sidecar) { name = "Different Sidecar", enableInstancing = true };
            var runtime = new Material(source) { name = "Shared Unmapped Runtime" };
            m_Objects.Add(other);m_Objects.Add(otherSidecar);m_Objects.Add(runtime);
            first.sharedMaterial = runtime;
            MeshRenderer second = CreateRendererSharing(first, "Renderer Specific B");
            MeshRenderer third = CreateRendererSharing(first, "Renderer Specific A Again");
            MeshRenderer fourth = CreateRendererSharing(first, "Renderer Specific B Again");
            var manifest = CreateManifest(source, sidecar);
            var entry = new RadialBrgMaterialManifestEntry();
            entry.Initialize(other, otherSidecar, "other");
            manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry> { manifest.Entries[0], entry });
            SetManifest(manifest);
            var originals = (Dictionary<Renderer, Material[]>)typeof(RadialGlobalRenderSystem)
                .GetField("s_RuntimeOriginalMaterials", System.Reflection.BindingFlags.Static |
                    System.Reflection.BindingFlags.NonPublic).GetValue(null);
            var renderers = new[] { first, second, third, fourth };
            try
            {
                for (int index = 0; index < renderers.Length; index++)
                {
                    Assert.That(originals.ContainsKey(renderers[index]), Is.False);
                    originals.Add(renderers[index], new[] { index % 2 == 0 ? source : other });
                }
                ProcessBrgRebuild();
                AssertDrawMaterials(first, sidecar, 1);AssertDrawMaterials(third, sidecar, 1);
                AssertDrawMaterials(second, otherSidecar, 1);AssertDrawMaterials(fourth, otherSidecar, 1);
                Assert.That(CameraTestBackend().BuildManifestResolutionCount, Is.EqualTo(3),
                    "共通runtimeの失敗1回と、異なる正本2件の成功だけを照合する");
            }
            finally
            {
                foreach (Renderer renderer in renderers)
                {
                    originals.Remove(renderer);
                }
            }
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>材質リストの長さが変わっても前のRendererの材質を残さず、材質の無いSubmeshは描きません。</summary>
        [Test]
        public void MaterialBuildScope_MaterialListsDoNotLeakBetweenRenderers()
        {
            CreateRenderer(out MeshRenderer first, out MeshFilter filter, out Material source, out Material sidecar);
            var other = new Material(source) { name = "Second Submesh Source" };
            var otherSidecar = new Material(sidecar) { name = "Second Submesh Sidecar", enableInstancing = true };
            m_Objects.Add(other);m_Objects.Add(otherSidecar);
            filter.sharedMesh.subMeshCount = 3;
            for (int index = 0; index < 3; index++)
            {
                filter.sharedMesh.SetTriangles(new[] { 0, 1, 2 }, index);
            }
            first.sharedMaterials = new[] { source, other };
            MeshRenderer second = CreateRendererSharing(first, "One Material After Two");
            second.sharedMaterials = new[] { source };
            var manifest = CreateManifest(source, sidecar);
            var entry = new RadialBrgMaterialManifestEntry();
            entry.Initialize(other, otherSidecar, "second");
            manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry> { manifest.Entries[0], entry });
            SetManifest(manifest);
            ProcessBrgRebuild();
            AssertDrawMaterials(second, sidecar, 1);
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(first, out var handle), Is.True);
            var references = CameraBackendField<System.Collections.IEnumerable>(CameraTestBackend(), "m_DrawReferences");
            var seen = new HashSet<int>();
            foreach (object reference in references)
            {
                var type = reference.GetType();
                if ((int)type.GetField("ResidentIndex").GetValue(reference) != handle.Slot)
                {
                    continue;
                }
                var key = (RadialSceneBatchKey)type.GetField("Key").GetValue(reference);
                Assert.That(type.GetField("Material").GetValue(reference),
                    Is.SameAs(key.SubmeshIndex == 0 ? sidecar : otherSidecar));
                Assert.That(seen.Add(key.SubmeshIndex), Is.True);
            }
            Assert.That(seen, Is.EquivalentTo(new[] { 0, 1 }));
            Assert.That(CameraTestBackend().BuildManifestResolutionCount, Is.EqualTo(2));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>失敗時の照合結果を残さず、同じmanifestが更新された後の再構築で復帰します。</summary>
        [Test]
        public void MaterialBuildScope_FailedPatchDoesNotRetainResolvedMaterial()
        {
            CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
            var manifest = CreateManifest(source, sidecar);
            SetManifest(manifest);
            ProcessBrgRebuild();
            var backend = CameraTestBackend();
            MeshRenderer added = CreateRendererSharing(first, "Added After Invalid Material");
            sidecar.enableInstancing = false;
            Assert.That(backend.TryPatchMembership(manifest, out string reason), Is.EqualTo(RadialSceneBatchPatchResult.Failed));
            StringAssert.Contains("sidecar instancing is disabled", reason);
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(added, out _), Is.False);
            var replacement = new Material(sidecar) { name = "Repaired Sidecar", enableInstancing = true };
            m_Objects.Add(replacement);
            var entry = new RadialBrgMaterialManifestEntry();
            entry.Initialize(source, replacement, "repaired");
            manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry> { entry });
            Assert.That(backend.TryPatchMembership(manifest, out reason), Is.EqualTo(RadialSceneBatchPatchResult.Applied), reason);
            AssertDrawMaterials(first, replacement, 1);
            AssertDrawMaterials(added, replacement, 1);
            Assert.That(backend.BuildManifestResolutionCount, Is.EqualTo(3),
                "初期構築・失敗した構築・修復後の構築をそれぞれ再照合する");
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 差分更新で加えたresidentも、全体の作り直しと同じ規則で環境光SHをGPUへ書きます。
        /// SHが0のままだとURPのDOTS経路で環境光が消え、黒く描かれます（CORE-O3-01）。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DynamicPatch_AddedResident_WritesSameShAsFullRebuild(bool fullDiscovery)
        {
            SphericalHarmonicsL2 previousAmbient = RenderSettings.ambientProbe;
            try
            {
                var ambient = new SphericalHarmonicsL2();
                ambient.AddAmbientLight(new Color(0.6f, 0.4f, 0.2f));
                RenderSettings.ambientProbe = ambient;
                CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
                RadialBrgMaterialManifest manifest = CreateManifest(source, sidecar);
                SetManifest(manifest);
                ProcessBrgRebuild();
                RadialSceneBatchBackend backend = CameraTestBackend();
                Assert.That(backend, Is.Not.Null);

                MeshRenderer added = CreateRendererSharing(first, "SH Patch Addition");
                added.transform.position = new Vector3(3f, 1f, -2f);
                RadialSceneBatchPatchResult result = fullDiscovery
                    ? backend.TryPatchMembership(manifest, out string reason)
                    : backend.TryPatchKnownMembership(
                        manifest,
                        new[] { added },
                        null,
                        null,
                        out reason);
                Assert.That(result, Is.EqualTo(RadialSceneBatchPatchResult.Applied), reason);
                Assert.That(CameraTestBackend(), Is.SameAs(backend));
                float[] patched = ReadResidentSh(backend.ResidentBufferDiagnosticsForRenderer(added.name));

                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialSceneBatchBackend rebuilt = CameraTestBackend();
                Assert.That(rebuilt, Is.Not.SameAs(backend), "全体の作り直しで新しいbackendへ替わる");
                float[] expected = ReadResidentSh(rebuilt.ResidentBufferDiagnosticsForRenderer(added.name));

                Assert.That(System.Array.Exists(expected, value => System.Math.Abs(value) > 1e-3f), Is.True,
                    "前提: 全体の作り直しで入ったresidentのSHは0ではない");
                for (int index = 0; index < expected.Length; index++)
                {
                    Assert.That(patched[index], Is.EqualTo(expected[index]).Within(1e-4f),
                        $"差分更新で入ったresidentのSH成分{index}が全体の作り直しと一致しない");
                }
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                RenderSettings.ambientProbe = previousAmbient;
            }
        }

        /// <summary>
        /// 差分更新で加える物のLight Probe焼成空間が解決できないときは、全体の作り直しと同じく
        /// Fail Closedにします。根拠のないSHで描かず、変更前の状態を保ったまま差分更新を失敗させます。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DynamicPatch_UnresolvableLightProbeSpace_FailsClosedWithoutMutation(bool fullDiscovery)
        {
            var displayRoot = new GameObject("Unresolvable Probe Display Root");
            var bakedRoot = new GameObject("Unresolvable Probe Baked Root");
            SceneManager.MoveGameObjectToScene(displayRoot, m_TestScene);
            SceneManager.MoveGameObjectToScene(bakedRoot, m_TestScene);
            m_Objects.Add(displayRoot);
            m_Objects.Add(bakedRoot);
            // 表示位置1e10を焼成空間へ写すと1e40になり、floatで有限に表せません。
            bakedRoot.transform.localScale = new Vector3(1e30f, 1f, 1f);
            displayRoot.AddComponent<OmniLightProbeSpace>().Configure(bakedRoot.transform);

            CreateRenderer(out MeshRenderer first, out _, out Material source, out Material sidecar);
            RadialBrgMaterialManifest manifest = CreateManifest(source, sidecar);
            SetManifest(manifest);
            ProcessBrgRebuild();
            RadialSceneBatchBackend backend = CameraTestBackend();
            Assert.That(backend, Is.Not.Null);
            int residentsBefore = RadialSceneBatchRendererService.ResidentInstanceCount;
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                first, out RadialSceneResidentHandle firstBefore), Is.True);

            MeshRenderer added = CreateRendererSharing(first, "Unresolvable Probe Addition");
            added.transform.SetParent(displayRoot.transform, false);
            added.transform.localPosition = new Vector3(1e10f, 0f, 0f);
            RadialSceneBatchPatchResult result = fullDiscovery
                ? backend.TryPatchMembership(manifest, out string reason)
                : backend.TryPatchKnownMembership(
                    manifest,
                    new[] { added },
                    null,
                    null,
                    out reason);

            Assert.That(result, Is.EqualTo(RadialSceneBatchPatchResult.Failed), reason);
            StringAssert.Contains("OmniLightProbeSpace", reason);
            StringAssert.Contains(
                "rendererEntityId=" + EntityId.ToULong(added.GetEntityId()),
                reason);
            Assert.That(backend.State, Is.EqualTo(RadialBatchBackendState.Active),
                "検証で止めた差分更新は旧backendを壊さない");
            Assert.That(CameraTestBackend(), Is.SameAs(backend));
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(added, out _), Is.False);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(residentsBefore));
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                first, out RadialSceneResidentHandle firstAfter), Is.True);
            Assert.That(firstAfter, Is.EqualTo(firstBefore));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>GPUバッファから読み戻した診断文字列のSHAr/SHAg/SHAbを12成分へ戻します。</summary>
        private static float[] ReadResidentSh(string diagnostics)
        {
            var values = new float[12];
            string[] names = { "shAr", "shAg", "shAb" };
            for (int vector = 0; vector < names.Length; vector++)
            {
                Match match = Regex.Match(diagnostics, "/" + names[vector] + @"=\(([^)]*)\)");
                Assert.That(match.Success, Is.True, "SHを読み戻せない: " + diagnostics);
                string[] parts = match.Groups[1].Value.Split(',');
                Assert.That(parts.Length, Is.EqualTo(4), diagnostics);
                for (int component = 0; component < 4; component++)
                {
                    values[vector * 4 + component] = float.Parse(
                        parts[component].Trim(),
                        System.Globalization.CultureInfo.InvariantCulture);
                }
            }

            return values;
        }

        [Test]
        public void CameraPacketSlot_PublishesComparisonSuppressionPerCameraAndClearsOnUpdate()
        {
            CreateRenderer(out _, out _, out Material source, out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchBackend backend = CameraTestBackend();
            Camera suppressedCamera = CreateCameraForResidentTest();
            Camera visibleCamera = CreateCameraForResidentTest();

            int suppressedSlot = PublishCameraForResidentTest(
                backend,
                suppressedCamera,
                Omni.Logical.Position3.Zero,
                relative: false,
                suppressComparisonTargets: true);
            int visibleSlot = PublishCameraForResidentTest(
                backend,
                visibleCamera,
                Omni.Logical.Position3.Zero,
                relative: false,
                suppressComparisonTargets: false);

            Assert.That(
                backend.IsComparisonTargetSuppressedForTesting(suppressedSlot),
                Is.True);
            Assert.That(
                backend.IsComparisonTargetSuppressedForTesting(visibleSlot),
                Is.False);

            PublishCameraForResidentTest(
                backend,
                suppressedCamera,
                Omni.Logical.Position3.Zero,
                relative: false,
                suppressComparisonTargets: false);
            Assert.That(
                backend.IsComparisonTargetSuppressedForTesting(suppressedSlot),
                Is.False);
        }

        /// <summary>本番のdraw referenceから対象residentに選ばれた全submeshの材質を確認します。</summary>
        private static void AssertDrawMaterials(MeshRenderer renderer, Material expected, int expectedCount)
        {
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(renderer, out var handle), Is.True);
            var references = CameraBackendField<System.Collections.IEnumerable>(CameraTestBackend(), "m_DrawReferences");
            int count = 0;
            foreach (object reference in references)
            {
                var type = reference.GetType();
                if ((int)type.GetField("ResidentIndex").GetValue(reference) != handle.Slot)
                {
                    continue;
                }
                Assert.That(type.GetField("Material").GetValue(reference), Is.SameAs(expected));
                count++;
            }
            Assert.That(count, Is.EqualTo(expectedCount));
        }

        private static RadialSceneBatchBackend CameraTestBackend() =>
            (RadialSceneBatchBackend)typeof(RadialSceneBatchRendererService)
                .GetField("s_Backend", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);
        private static T CameraBackendField<T>(RadialSceneBatchBackend backend, string name) =>
            (T)backend.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(backend);
        private Camera CreateCameraForResidentTest()
        {
            var owner = new GameObject("Resident Camera");
            SceneManager.MoveGameObjectToScene(owner, m_TestScene);m_Objects.Add(owner);
            Camera camera = owner.AddComponent<Camera>();camera.enabled = false;
            return camera;
        }
        /// <summary>内部状態の擬似公開ではなく、本番のSetSharedCameraPacketを通します。画面入力の代替ではありません。</summary>
        private static int PublishCameraForResidentTest(RadialSceneBatchBackend backend, Camera camera,
            Omni.Logical.Position3 center, bool relative, bool suppressComparisonTargets = false)
        {
            var flags = System.Reflection.BindingFlags.NonPublic;
            object packet = CreateCameraPacketForResidentTest(
                camera, center, relative, suppressComparisonTargets);
            Assert.That(backend.GetType().GetMethod("SetSharedCameraPacket", flags | System.Reflection.BindingFlags.Instance)
                .Invoke(backend, new[] { (object)camera, packet }), Is.EqualTo(true));
            var slots = CameraBackendField<Dictionary<ulong, int>>(backend, "m_CameraPacketSlots");
            return slots[EntityId.ToULong(camera.GetEntityId())];
        }
        private static void PublishCameraThroughServiceForResidentTest(Camera camera,
            Omni.Logical.Position3 center, bool relative)
        {
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            object packet = CreateCameraPacketForResidentTest(camera, center, relative);
            typeof(RadialSceneBatchRendererService).GetMethod("ForwardSharedCameraPacket", flags)
                .Invoke(null, new[] { (object)camera, packet });
        }
        /// <summary>
        /// カメラごとの常駐物 1 つあたりの送る量(バイト): 相対位置・指数・描画の中心(物体座標)の上位・下位の float4 が 4 つ
        /// (2026-11-13 に描画の中心の 2 つが加わり、32 から 64 になった)。
        /// </summary>
        private const int ResidentUploadBytes = 4 * 4 * sizeof(float);

        private static object CreateCameraPacketForResidentTest(Camera camera,
            Omni.Logical.Position3 center, bool relative, bool suppressComparisonTargets = false)
        {
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            var global = typeof(RadialGlobalRenderSystem);
            object parameters = global.GetMethod("CreateIdentityParameters", flags)
                .Invoke(null, new object[] { camera });
            var packetType = global.GetNestedType("SharedCameraPacket", flags);
            // 引数の数ではなく名前で選ぶ(後から省略できる引数が足されても、同じ構築子を使う。投影分離の splitProjection など)。
            var constructor = System.Array.Find(packetType.GetConstructors(flags),
                candidate => System.Array.Exists(candidate.GetParameters(),
                    parameter => parameter.Name == "suppressRadialComparisonTargets"));
            Assert.That(constructor, Is.Not.Null, "SharedCameraPacket の構築子(suppressRadialComparisonTargets を受け取るもの)");
            var named = new System.Collections.Generic.Dictionary<string, object>
            {
                ["enabled"] = true,
                ["labelVisible"] = true,
                ["usesCameraRelativeInstanceData"] = relative,
                ["hasLogicalCenter"] = relative,
                ["logicalCenter"] = center,
                ["parameters"] = parameters,
                ["originRelative"] = Vector4.zero,
                ["suppressRadialComparisonTargets"] = suppressComparisonTargets,
            };
            System.Reflection.ParameterInfo[] infos = constructor.GetParameters();
            var arguments = new object[infos.Length];
            for (int i = 0; i < infos.Length; i++)
            {
                if (named.TryGetValue(infos[i].Name, out object value)) { arguments[i] = value; }
                else
                {
                    Assert.That(infos[i].HasDefaultValue, Is.True, "SharedCameraPacket の構築子に、試験が知らない必須の引数があります: " + infos[i].Name);
                    arguments[i] = infos[i].DefaultValue ?? System.Activator.CreateInstance(infos[i].ParameterType);
                }
            }
            return constructor.Invoke(arguments);
        }
        private static void AssertCameraResidentPosition(RadialSceneBatchBackend backend, MeshRenderer renderer,
            int slot, Omni.Logical.Position3 center)
        {
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(renderer, out var handle), Is.True);
            Assert.That(Omni.Logical.RenderPose.TryResolve(renderer.transform, out var pose), Is.True);
            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(center, pose, out var expected), Is.True);
            int index = slot * CameraBackendField<RadialSceneBatchGpuLayout>(backend, "m_Layout").InstanceCapacity + handle.Slot;
            var positions = CameraBackendField<Unity.Collections.NativeArray<Vector4>>(backend, "m_CameraRelativeTransformRelative");
            var exponents = CameraBackendField<Unity.Collections.NativeArray<Vector4>>(backend, "m_CameraRelativeTransformExponents");
            Assert.That(positions[index], Is.EqualTo(new Vector4(expected.RelativePositionMantissa.x,
                expected.RelativePositionMantissa.y, expected.RelativePositionMantissa.z, 0)));
            Assert.That(exponents[index], Is.EqualTo(new Vector4(expected.RelativePositionExponent, expected.BasisExponent, 0, 1)));
        }

        /// <summary>
        /// Editorの判定は、明示登録もOmniの実行時クローンでもない非永続Materialを使うRendererだけを
        /// Scene BRGから外します（スクリプトがEditモードで作る照明ごとの複製でPlay準備全体を止めないため）。
        /// このFixtureはSetUpで判定を外すので、ここでだけ登録し直して確かめます。
        /// </summary>
        [Test]
        public void UnmappedSceneMaterial_EditorPredicate_ExcludesOnlyUnregisteredNonPersistentMaterial()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out _, out _);
            Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(renderer), Is.False,
                "Without the Editor predicate the fixture material stands in for an asset.");

            RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial(
                Omni.Editor.BatchRendering.RadialSceneBrgUnmappedMaterialRegistration.IsUnmapped);
            LogAssert.Expect(
                LogType.Log,
                new Regex(
                    @"\[Omni\]\[Scene BRG\] Scene BRG Service Test Renderer uses a Material that is not a persistent asset",
                    RegexOptions.CultureInvariant));
            Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(renderer), Is.True);

            RadialBatchInstanceHandle registration = RadialBatchRendererRegistry.Register(renderer);
            try
            {
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(renderer), Is.False,
                    "An explicitly registered renderer keeps its own material contract.");
            }
            finally
            {
                RadialBatchRendererRegistry.Unregister(registration);
            }
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// Providerが例外を出したRegisterは、Entry・空きindex・索引のどれも変えず、
        /// 例外を呼び出し側へそのまま伝えます（CORE-S2-03）。
        /// </summary>
        [Test]
        public void Register_ProviderThrows_LeavesNoPartialRegistration()
        {
            CreateRenderer(out MeshRenderer probeRenderer, out _, out _, out _);
            CreateRenderer(out MeshRenderer failingRenderer, out _, out _, out _);
            CreateRenderer(out MeshRenderer nextRenderer, out _, out _, out _);
            int registeredBefore = RadialBatchRendererRegistry.RegisteredRendererCount;

            // 空きindexを1つ作っておき、失敗したRegisterがそれを持ち去らないことを見る。
            RadialBatchInstanceHandle probe = RadialBatchRendererRegistry.Register(probeRenderer);
            Assert.That(RadialBatchRendererRegistry.Unregister(probe), Is.True);

            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                RadialBatchRendererRegistry.Register(
                    failingRenderer, new ThrowingInstanceDataProvider()));

            Assert.That(
                RadialBatchRendererRegistry.RegisteredRendererCount,
                Is.EqualTo(registeredBefore));
            var collected = new List<MeshRenderer>();
            RadialBatchRendererRegistry.AppendRegisteredRenderers(collected);
            Assert.That(collected.Contains(failingRenderer), Is.False,
                "失敗したRegisterの中途半端なEntryがBRGの自動収集へ渡っている");

            RadialBatchInstanceHandle next = RadialBatchRendererRegistry.Register(nextRenderer);
            try
            {
                Assert.That(next.Index, Is.EqualTo(probe.Index),
                    "失敗したRegisterが空きindexを返さず持ち去っている");
            }
            finally
            {
                RadialBatchRendererRegistry.Unregister(next);
            }
        }

        private sealed class ThrowingInstanceDataProvider : IRadialBatchInstanceDataProvider
        {
            public void WriteInstanceData(RadialBatchInstanceWriter writer)
            {
                writer.SetFloat(Shader.PropertyToID("_OmniTestThrowing"), float.NaN);
            }
        }

        /// <summary>除外マーカーがない通常の地形を調べるだけでEditorのmissing-component文字列を生成しません。</summary>
        [Test]
        public void ExclusionCheck_MissingMarker_DoesNotAllocate()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out _, out _);
            bool excluded = false;
            for (int index = 0; index < 16; index++)
            {
                excluded |= RadialSceneBatchRendererExclusion.IsExcluded(renderer);
            }
            using var recorder = RadialSceneBatchCoreTests.StartCalibratedAllocationRecorder();
            for (int index = 0; index < 128; index++)
            {
                excluded |= RadialSceneBatchRendererExclusion.IsExcluded(renderer);
            }
            recorder.Stop();
            Assert.That(excluded, Is.False);
            Assert.That(RadialSceneBatchCoreTests.GetAllocationCount(recorder), Is.Zero,
                "除外されていないRendererが大部分なので、missing-marker検索は無割り当てにする");
        }

        [SetUp]
        public void SetUp()
        {
            // Editorは「永続資産でないMaterialはsidecarを作れない」として、そのRendererをScene BRGの候補から外す
            // 判定を登録します（RadialSceneBrgUnmappedMaterialRegistration）。このFixtureはsidecarの対応を
            // Manifestで直接与え、メモリ上のMaterialを資産の代わりに使うので、その判定はテスト中だけ外します。
            // 外さないと全Rendererが候補から外れ、backendが作られません（2026-10-09のEditor.logで確認）。
            // 判定そのものはUnmappedSceneMaterial_EditorPredicate_*が登録し直して確かめます。退避はSetUpの最初に行います。
            m_PreviousUnmappedSceneMaterial = ReadUnmappedSceneMaterialPredicate();
            m_UnmappedSceneMaterialSaved = true;
            RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial(null);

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
            if (m_UnmappedSceneMaterialSaved)
            {
                RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial(
                    m_PreviousUnmappedSceneMaterial);
                m_PreviousUnmappedSceneMaterial = null;
                m_UnmappedSceneMaterialSaved = false;
            }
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
            LogAssert.Expect(
                LogType.Error,
                new Regex(
                    @"\[Omni\]\[Scene BRG\] " + Regex.Escape(reason),
                    RegexOptions.CultureInvariant));

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            Assert.That(RadialSceneBatchRendererService.BackendState,
                Is.EqualTo(RadialBatchBackendState.Disabled));
            Assert.That(RadialSceneBatchRendererService.LastFailureReason,
                Is.EqualTo(reason));
        }

        /// <summary>
        /// 標準のPlayer（対数を使わず、manifestを埋め込まないビルド）では、manifestが無いのは仕様です
        /// （2026-10-09の判断: 対数を使わないビルドにOmniは関与せず、Sceneは通常の描画）。Errorにしない。
        /// Boat Attackの標準Playerの巡回で、起動の最初に必ずErrorが出ていた。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_MissingManifest_StandardPlayerRuntime_StaysQuiet()
        {
            RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(true);
            try
            {
                ProcessBrgRebuild();

                Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
                Assert.That(RadialSceneBatchRendererService.BackendState,
                    Is.EqualTo(RadialBatchBackendState.Disabled));
                Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty,
                    "a standard Player without a manifest is not a failure");
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(false);
            }
        }

        /// <summary>標準のPlayerとして静かにLegacyで描いていても、あとからRadialCameraが有効になったら、manifestが無いことは構成の不備として報告する。</summary>
        [Test]
        public void ProcessPendingChanges_MissingManifest_StandardPlayerRuntime_ReportsOnceRadialCameraIsEnabled()
        {
            const string reason = "No active Scene BRG manifest entry is available.";
            RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(true);
            try
            {
                ProcessBrgRebuild();
                LogAssert.NoUnexpectedReceived();

                // RadialCameraが有効になった通知（編集モードではOnEnableが走らないので、処理を直接呼ぶ）。
                RadialSceneBatchRendererService.NotifyRadialCameraEnabledForTests();

                LogAssert.Expect(
                    LogType.Error,
                    new Regex(
                        @"\[Omni\]\[Scene BRG\] " + Regex.Escape(reason),
                        RegexOptions.CultureInvariant));
                ProcessBrgRebuild();

                Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.EqualTo(reason));
            }
            finally
            {
                RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(false);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessPendingChanges_EmptyBuildManifest_ReportsOnlyAnUnverifiedScene(bool loadUnverifiedScene)
        {
            string folder = null;
            Scene unverified = default;
            try
            {
                if (loadUnverifiedScene)
                {
                    // 名前の無い Scene が開いていると、次の Scene を足せません。先に一時フォルダーへ保存します。
                    string folderPath = AssetDatabase.GenerateUniqueAssetPath("Assets/__OmniEmptyBuildManifestTest");
                    Assert.That(AssetDatabase.CreateFolder("Assets", folderPath.Substring("Assets/".Length)), Is.Not.Empty);
                    folder = folderPath;
                    Assert.That(EditorSceneManager.SaveScene(m_TestScene, folder + "/Verified.unity"), Is.True);
                    unverified = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                }

                RadialSceneBatchRendererService.ResetManifestStateForTests();
                RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(true);
                var owner = new GameObject("Verified empty scene manifest");
                m_Objects.Add(owner);
                SceneManager.MoveGameObjectToScene(owner, m_TestScene);
                var manifest = owner.AddComponent<RadialBrgSceneManifest>();
                manifest.InitializeForBuild(new List<RadialBrgMaterialManifestEntry>());
                RadialSceneBatchRendererService.NotifyRadialCameraEnabledForTests();

                const string reason = "No active Scene BRG manifest entry is available.";
                if (loadUnverifiedScene)
                {
                    LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(reason), RegexOptions.CultureInvariant));
                }

                ProcessBrgRebuild();

                Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
                Assert.That(RadialSceneBatchRendererService.LastFailureReason,
                    Is.EqualTo(loadUnverifiedScene ? reason : string.Empty));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(false);
                if (unverified.IsValid())
                {
                    EditorSceneManager.CloseScene(unverified, true);
                }
                if (folder != null)
                {
                    m_TestScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    AssetDatabase.DeleteAsset(folder);
                }
            }
        }

        [TestCase(true, false, false, false)]
        [TestCase(true, false, true, true)]
        [TestCase(true, true, false, true)]
        [TestCase(false, false, false, true)]
        [TestCase(false, true, false, true)]
        public void ShouldReportMissingManifest_Truth(
            bool noEntries, bool isEditor, bool radialCameraSeen, bool expected)
        {
            Assert.That(
                RadialSceneBatchRendererService.ShouldReportMissingManifest(
                    noEntries, isEditor, radialCameraSeen),
                Is.EqualTo(expected));
        }

        [Test]
        public void TryCreateMerged_WithoutEntries_FlagsNoEntries()
        {
            bool created = RadialBrgMaterialManifest.TryCreateMerged(
                new RadialBrgSceneManifest[0],
                out RadialBrgMaterialManifest merged,
                out string reason,
                out bool noEntries);

            Assert.That(created, Is.False);
            Assert.That(merged, Is.Null);
            Assert.That(noEntries, Is.True);
            Assert.That(reason, Is.Not.Empty);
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
        [TestCase("MicroMove")]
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
                case "MicroMove":
                    Vector3 old = changedRenderer.transform.localPosition;
                    changedRenderer.transform.localPosition = old + Vector3.right * 0.000001f;
                    Assert.That(changedRenderer.transform.localPosition.x, Is.Not.EqualTo(old.x));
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
        /// 明示登録による追加では、既存residentのMesh・材質・BatchKeyを再評価しません。
        /// 月面LODが1パッチ追加するたびに全球Sceneを再走査しないための熱経路契約です。
        /// </summary>
        [Test]
        public void RegisteredMembershipDelta_AdditionEvaluatesOnlyAddedRenderer()
        {
            CreateRenderer(
                out MeshRenderer first,
                out _,
                out Material source,
                out Material sidecar);
            for (int index = 1; index < 32; index++)
            {
                CreateRendererSharing(first, "Unchanged Resident " + index);
            }

            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchBackend backend = CameraTestBackend();
            int evaluationsBefore = backend.BuildRendererEvaluationCount;

            MeshRenderer added = CreateRendererSharing(first, "Registered Delta Addition");
            RadialBatchInstanceHandle registration =
                RadialBatchRendererRegistry.Register(added);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(CameraTestBackend(), Is.SameAs(backend));
            Assert.That(
                backend.BuildRendererEvaluationCount - evaluationsBefore,
                Is.EqualTo(1),
                "明示追加は追加RendererだけのBuildRecordsを作る");
            Assert.That(
                RadialSceneBatchRendererService.ResidentInstanceCount,
                Is.EqualTo(33));
            Assert.That(
                RadialBatchRendererRegistry.Unregister(registration),
                Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>MeshCollider用のnull Material Rendererを自動BRG対象へ誤収集しません。</summary>
        [Test]
        public void ProcessPendingChanges_AutomaticRendererWithoutMaterial_IsIgnored()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            renderer.sharedMaterials = new Material[] { null };
            SetManifest(CreateManifest(source, sidecar));

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.False);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.Zero);
            Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty);
            Assert.That(renderer.forceRenderingOff, Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 明示解除では対象slotと描画参照だけを外し、残存RendererのUnityプロパティを読み直しません。
        /// </summary>
        [Test]
        public void RegisteredMembershipDelta_RemovalEvaluatesNoSurvivingRenderer()
        {
            CreateRenderer(
                out MeshRenderer survivor,
                out _,
                out Material source,
                out Material sidecar);
            MeshRenderer removed =
                CreateRendererSharing(survivor, "Registered Delta Removal");
            RadialBatchInstanceHandle registration =
                RadialBatchRendererRegistry.Register(removed);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchBackend backend = CameraTestBackend();
            int evaluationsBefore = backend.BuildRendererEvaluationCount;

            Assert.That(
                RadialBatchRendererRegistry.Unregister(registration),
                Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(CameraTestBackend(), Is.SameAs(backend));
            Assert.That(
                backend.BuildRendererEvaluationCount - evaluationsBefore,
                Is.Zero,
                "削除だけなら残存RendererのBuildRecords評価は不要");
            Assert.That(
                RadialSceneBatchRendererService.ResidentInstanceCount,
                Is.EqualTo(1));
            Assert.That(removed.forceRenderingOff, Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 同じ安全境界までに登録と解除が相殺されたRendererは、residentにも評価対象にも残しません。
        /// </summary>
        [Test]
        public void RegisteredMembershipDelta_AddThenRemoveBeforeTickCoalescesToNoChange()
        {
            CreateRenderer(
                out MeshRenderer survivor,
                out _,
                out Material source,
                out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchBackend backend = CameraTestBackend();
            int evaluationsBefore = backend.BuildRendererEvaluationCount;
            RadialSceneResidentDiagnostics diagnosticsBefore =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;

            MeshRenderer transient =
                CreateRendererSharing(survivor, "Coalesced Registered Resident");
            RadialBatchInstanceHandle registration =
                RadialBatchRendererRegistry.Register(transient);
            Assert.That(
                RadialBatchRendererRegistry.Unregister(registration),
                Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(CameraTestBackend(), Is.SameAs(backend));
            Assert.That(
                backend.BuildRendererEvaluationCount - evaluationsBefore,
                Is.Zero);
            Assert.That(
                RadialSceneBatchRendererService.ResidentInstanceCount,
                Is.EqualTo(1));
            Assert.That(
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics
                    .PatchCount,
                Is.EqualTo(diagnosticsBefore.PatchCount));
            Assert.That(transient.forceRenderingOff, Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 満杯のGPU pageでも同じ更新境界の削除slotを追加へ再利用し、
        /// resident総数が増えないLOD入替えを容量拡張Rebuildへ昇格させません。
        /// </summary>
        [Test]
        public void RegisteredMembershipDelta_FullPageReplacementReusesRemovedSlot()
        {
            CreateRenderer(
                out MeshRenderer first,
                out _,
                out Material source,
                out Material sidecar);
            MeshRenderer removed = null;
            for (int index = 1; index < 255; index++)
            {
                MeshRenderer renderer =
                    CreateRendererSharing(first, "Full Page Resident " + index);
                if (index == 254)
                {
                    removed = renderer;
                }
            }

            Assert.That(removed, Is.Not.Null);
            RadialBatchInstanceHandle removedRegistration =
                RadialBatchRendererRegistry.Register(removed);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    removed,
                    out RadialSceneResidentHandle removedHandle),
                Is.True);
            int backendGeneration =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();

            MeshRenderer replacement =
                CreateRendererSharing(first, "Full Page Replacement");
            RadialBatchInstanceHandle replacementRegistration =
                RadialBatchRendererRegistry.Register(replacement);
            Assert.That(
                RadialBatchRendererRegistry.Unregister(removedRegistration),
                Is.True);
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.EqualTo(backendGeneration),
                "純粋な入替えでGPU pageを拡張しない");
            Assert.That(
                RadialSceneBatchRendererService.ResidentInstanceCount,
                Is.EqualTo(255));
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    replacement,
                    out RadialSceneResidentHandle replacementHandle),
                Is.True);
            Assert.That(replacementHandle.Slot, Is.EqualTo(removedHandle.Slot));
            Assert.That(
                replacementHandle.Generation,
                Is.Not.EqualTo(removedHandle.Generation));
            Assert.That(removed.forceRenderingOff, Is.False);
            Assert.That(replacement.forceRenderingOff, Is.True);
            RadialSceneResidentDiagnostics diagnostics =
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
            Assert.That(diagnostics.RebuildCount, Is.Zero);
            Assert.That(diagnostics.ResidentAddedCount, Is.EqualTo(1));
            Assert.That(diagnostics.ResidentRemovedCount, Is.EqualTo(1));
            Assert.That(
                RadialBatchRendererRegistry.Unregister(replacementRegistration),
                Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 対象Rendererを断定できない通知はcold discoveryを維持し、全residentを再検証します。
        /// </summary>
        [Test]
        public void FullDiscoveryPatch_UnknownChangeReevaluatesAllResidents()
        {
            CreateRenderer(
                out MeshRenderer first,
                out _,
                out Material source,
                out Material sidecar);
            for (int index = 1; index < 8; index++)
            {
                CreateRendererSharing(first, "Discovery Resident " + index);
            }

            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchBackend backend = CameraTestBackend();
            int evaluationsBefore = backend.BuildRendererEvaluationCount;

            RadialSceneBatchRendererService.RequestPatch();
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(CameraTestBackend(), Is.SameAs(backend));
            Assert.That(
                backend.BuildRendererEvaluationCount - evaluationsBefore,
                Is.EqualTo(8));
            Assert.That(
                RadialSceneBatchRendererService.ResidentInstanceCount,
                Is.EqualTo(8));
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

            int poseBuildsBefore = RadialSceneBatchRendererService.BuildPoseResolutionCountForDiagnostics;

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
            Assert.That(RadialSceneBatchRendererService.BuildPoseResolutionCountForDiagnostics,
                Is.EqualTo(poseBuildsBefore + 1), "追加residentだけを解決し、既存姿勢は変更通知経路へ任せます。");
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
        /// 動的LODが複数pageを越えて増える場合、実際のoverflow後は現capacityの2倍を
        /// 予約し、次の256件だけで再び全backendを構築し直さないようにします。
        /// </summary>
        [Test]
        public void DynamicPatch_RepeatedPageOverflow_ReservesGeometricGrowthCapacity()
        {
            CreateRenderer(
                out MeshRenderer firstRenderer,
                out _,
                out Material source,
                out Material sidecar);
            for (int index = 1; index < 255; index++)
            {
                CreateRendererSharing(firstRenderer, $"Growth Resident {index}");
            }

            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(
                CameraBackendField<RadialSceneBatchGpuLayout>(
                    CameraTestBackend(),
                    "m_Layout").InstanceCapacity,
                Is.EqualTo(256));

            var runtimeHandles = new List<RadialBatchInstanceHandle>();
            MeshRenderer firstOverflow = CreateRendererSharing(
                firstRenderer,
                "First Growth Overflow");
            runtimeHandles.Add(RadialBatchRendererRegistry.Register(firstOverflow));
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(
                CameraBackendField<RadialSceneBatchGpuLayout>(
                    CameraTestBackend(),
                    "m_Layout").InstanceCapacity,
                Is.EqualTo(512));

            for (int index = 0; index < 255; index++)
            {
                MeshRenderer filler = CreateRendererSharing(
                    firstRenderer,
                    $"Second Growth Page {index}");
                runtimeHandles.Add(RadialBatchRendererRegistry.Register(filler));
            }
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(511));

            int generationBeforeSecondOverflow =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();
            MeshRenderer secondOverflow = CreateRendererSharing(
                firstRenderer,
                "Second Growth Overflow");
            runtimeHandles.Add(RadialBatchRendererRegistry.Register(secondOverflow));
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(512));
            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.GreaterThan(generationBeforeSecondOverflow));
            Assert.That(
                CameraBackendField<RadialSceneBatchGpuLayout>(
                    CameraTestBackend(),
                    "m_Layout").InstanceCapacity,
                Is.EqualTo(1024),
                "3 pageへぴったり拡張せず、次の動的LOD追加へ幾何級数の余裕を残します。");
            Assert.That(
                RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics.RebuildCount,
                Is.EqualTo(1));
            LogAssert.NoUnexpectedReceived();

            foreach (RadialBatchInstanceHandle handle in runtimeHandles)
            {
                Assert.That(RadialBatchRendererRegistry.Unregister(handle), Is.True);
            }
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
        /// Player には Editor の hierarchy 差分が無いので、GameObject を残して MeshRenderer の部品だけを
        /// 壊しても、毎回の常駐データ更新で見つけて登録から外します（CORE-O3-07）。
        /// Logical を持つ物でも、姿勢が変わった時点で Scene BRG 全体を Fatal で止めません。
        /// テストは同期で進むため、Editor 連携（ObjectChangeEvents は後の Editor 更新で届く）は間に入りません。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DestroyedRendererComponentOnly_IsRemovedWithoutFatal(bool logical)
        {
            CreateRenderer(
                out MeshRenderer removedRenderer,
                out _,
                out Material source,
                out Material sidecar);
            Omni.Logical.Transform logicalTransform = logical
                ? removedRenderer.gameObject.AddComponent<Omni.Logical.Transform>()
                : null;
            MeshRenderer survivorRenderer =
                DuplicateRenderer(removedRenderer, "Surviving Resident");
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            ulong removedEntityId = EntityId.ToULong(removedRenderer.GetEntityId());
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForEntityDiagnostics(
                    removedEntityId,
                    out _),
                Is.True);
            int backendGeneration =
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics;
            GameObject keptObject = removedRenderer.gameObject;

            Object.DestroyImmediate(removedRenderer);
            Assert.That(keptObject != null, Is.True, "GameObject は残し、部品だけを壊す");
            if (logical)
            {
                Quaternion rotation = Quaternion.Euler(0f, 30f, 0f);
                Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                    rotation.x, rotation.y, rotation.z, rotation.w,
                    out Omni.Logical.Quaternion logicalRotation), Is.True);
                logicalTransform.LocalRotation = logicalRotation;
            }

            // 1 回目で見つけて取り除く要求を出し、2 回目の安全な境界で差分として外す。
            RadialSceneBatchRendererService.ProcessPendingChanges();
            RadialSceneBatchRendererService.ProcessPendingChanges();

            Assert.That(
                RadialSceneBatchRendererService.BackendState,
                Is.EqualTo(RadialBatchBackendState.Active));
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForEntityDiagnostics(
                    removedEntityId,
                    out _),
                Is.False);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    survivorRenderer,
                    out _),
                Is.True);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(
                RadialSceneBatchRendererService.BackendGenerationForDiagnostics,
                Is.EqualTo(backendGeneration),
                "全体の作り直しではなく、差分で外す");
            Assert.That(survivorRenderer.forceRenderingOff, Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 所有権の受け渡しの途中で例外が出ても、旧 backend から移した lease を旧 backend へ戻し、
        /// 新しく抑止した Renderer は元へ戻します（CORE-O3-02）。
        /// 1 つの Renderer はちょうど 1 つの所有者に抑止される、という不変条件を確かめます。
        /// </summary>
        [Test]
        public void OwnershipActivation_FailureMidway_ReturnsTransferredLeasesToPreviousBackend()
        {
            CreateRenderer(
                out MeshRenderer existingRenderer,
                out _,
                out Material source,
                out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchBackend previous = CameraTestBackend();
            Assert.That(previous, Is.Not.Null);
            Assert.That(previous.OwnedRendererCount, Is.EqualTo(1));
            Assert.That(existingRenderer.forceRenderingOff, Is.True);

            MeshRenderer addedRenderer =
                CreateRendererSharing(existingRenderer, "Ownership Rollback Added");
            int steps = 0;
            RadialSceneBatchBackend.OwnershipActivationStepHookForTests = _ =>
            {
                // 2 つ目（移した物と新しく抑止した物の両方を候補へ加えた後）で失敗させる。
                if (++steps == 2)
                {
                    throw new System.InvalidOperationException("injected ownership failure");
                }
            };
            LogAssert.Expect(
                LogType.Error,
                new Regex(@"\[Omni\]\[Scene BRG\] Fatal fault.*injected ownership failure"));
            LogAssert.Expect(
                LogType.Error,
                new Regex(@"\[Omni\]\[Scene BRG\] Ownership activation failed: injected ownership failure"));
            try
            {
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
            }
            finally
            {
                RadialSceneBatchBackend.OwnershipActivationStepHookForTests = null;
            }

            Assert.That(steps, Is.EqualTo(2), "候補は 2 つの Renderer を受け取ろうとした");
            Assert.That(CameraTestBackend(), Is.SameAs(previous), "旧 backend が稼働を続ける");
            Assert.That(previous.State, Is.EqualTo(RadialBatchBackendState.Active));
            Assert.That(previous.OwnedRendererCount, Is.EqualTo(1),
                "旧 backend が描き続ける物は、旧 backend の所有に戻る");
            Assert.That(existingRenderer.forceRenderingOff, Is.True,
                "旧 backend が BRG で描くので、元の Renderer は抑止したまま（二重に描かない）");
            Assert.That(
                RadialSceneBatchRendererService.IsRendererWarpExcludedForTests(existingRenderer),
                Is.True);
            Assert.That(addedRenderer.forceRenderingOff, Is.False,
                "どの backend も描かない物は、通常の描画に戻る");
            Assert.That(
                RadialSceneBatchRendererService.IsRendererWarpExcludedForTests(addedRenderer),
                Is.False);

            // 戻した lease は旧 backend の解放で正しく元へ戻せる（世代が一致している）。
            RadialBatchRendererRegistry.Mode = RadialSceneBatchBackendMode.Legacy;
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(existingRenderer.forceRenderingOff, Is.False);
            Assert.That(
                RadialSceneBatchRendererService.IsRendererWarpExcludedForTests(existingRenderer),
                Is.False);
        }

        /// <summary>
        /// 影（Light view）は描画中の Camera の枠を使います。Camera B の準備が失敗したら、
        /// 直前の Camera A の枠を B の影に使わず、変換しない枠 0 に落とします（CORE-O3-03）。
        /// 失敗は枠の不足で起こします（63 個の Camera で枠を使い切る）。
        /// </summary>
        [Test]
        public void CameraPacketPreparationFailure_DoesNotLeavePreviousCameraSlotForShadows()
        {
            CreateRenderer(out _, out _, out Material source, out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            RadialSceneBatchBackend backend = CameraTestBackend();
            Camera cameraA = CreateCameraForResidentTest();
            int slotA = PublishCameraForResidentTest(
                backend, cameraA, Omni.Logical.Position3.Zero, relative: false);
            for (int index = 2; index < RadialSceneBatchGpuLayout.CameraPacketCapacity; index++)
            {
                PublishCameraForResidentTest(
                    backend,
                    CreateCameraForResidentTest(),
                    Omni.Logical.Position3.Zero,
                    relative: false);
            }

            // A をもう一度準備して、描画中の枠を A にしてから B を準備する。
            Assert.That(
                PublishCameraForResidentTest(
                    backend, cameraA, Omni.Logical.Position3.Zero, relative: false),
                Is.EqualTo(slotA));
            Assert.That(CameraBackendField<int>(backend, "m_CurrentRenderingCameraPacketSlot"),
                Is.EqualTo(slotA));

            Camera cameraB = CreateCameraForResidentTest();
            var instanceFlags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            object packetB = CreateCameraPacketForResidentTest(
                cameraB, Omni.Logical.Position3.Zero, relative: false);
            Assert.That(
                backend.GetType().GetMethod("SetSharedCameraPacket", instanceFlags)
                    .Invoke(backend, new[] { (object)cameraB, packetB }),
                Is.EqualTo(false),
                "枠が足りないので B の準備は失敗する");

            Assert.That(CameraBackendField<int>(backend, "m_CurrentRenderingCameraPacketSlot"),
                Is.Zero, "B の影に A の枠を使わない");
            object[] arguments =
            {
                BatchCullingViewType.Light,
                cameraB.GetEntityId(),
                -1,
            };
            object batchId = backend.GetType().GetMethod("ResolveCullingBatchId", instanceFlags)
                .Invoke(backend, arguments);
            Assert.That(arguments[2], Is.Zero, "B の影は変換しない枠 0 を使う");
            Assert.That(batchId, Is.EqualTo(CameraBackendField<BatchID>(backend, "m_BatchId")));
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
        /// 非Active Rendererの未知MPBは、Omniの残留MPBとして暗黙採用しません。そのRendererだけを
        /// 通常描画へ残し（MPBを保持）、他RendererのScene BRG有効化は妨げません。以前はScene全体の
        /// 有効化を中止していたため、除外マーカーを失った素材を読み込むだけでBRGが止まりました。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_InactiveExternalPropertyBlock_StaysNativeWithoutBlockingActivation()
        {
            CreateRenderer(
                out MeshRenderer residentRenderer,
                out _,
                out Material source,
                out Material sidecar);
            MeshRenderer renderer = DuplicateRenderer(residentRenderer, "InactiveExternal");
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", Color.magenta);
            renderer.SetPropertyBlock(block);
            renderer.gameObject.SetActive(false);
            SetManifest(CreateManifest(source, sidecar));
            LogAssert.Expect(
                LogType.Log,
                new Regex(
                    @"\[Omni\]\[Scene BRG\] InactiveExternal has an external MaterialPropertyBlock",
                    RegexOptions.CultureInvariant));

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(residentRenderer.forceRenderingOff, Is.True);
            Assert.That(renderer.forceRenderingOff, Is.False);
            var restored = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(restored);
            Assert.That(restored.GetColor("_BaseColor"), Is.EqualTo(Color.magenta));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>スクリプトやアニメーションがenabledを変えたら、知らせが無くても表示だけを切り替えます。</summary>
        [Test]
        public void SourceChange_RendererEnabled_SwitchesVisibilityAndKeepsResident()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out Material source, out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                renderer, out RadialSceneResidentHandle before), Is.True);

            foreach (bool enabled in new[] { false, true })
            {
                renderer.enabled = enabled;
                RadialSceneBatchRendererService.ApplySourceChanges();

                Assert.That(RadialSceneBatchRendererService.TryGetResidentEnabledForDiagnostics(
                    before, out bool visible), Is.True, "同じresidentのまま");
                Assert.That(visible, Is.EqualTo(enabled));
            }

            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// batchの分け方が変わる設定を変えたRendererだけを、通常の描画へ戻します。次の再構築では、
        /// いまの設定でBRGへ戻ります。
        /// </summary>
        [TestCase("shadow")]
        [TestCase("layer")]
        [TestCase("mesh")]
        [TestCase("material")]
        [TestCase("materialList")]
        [TestCase("receiveShadows")]
        [TestCase("renderingLayerMask")]
        public void SourceChange_BatchSetting_ReturnsOnlyThatRendererToNative(string change)
        {
            CreateRenderer(out MeshRenderer kept, out _, out Material source, out Material sidecar);
            MeshRenderer changed = CreateRendererSharing(kept, "Changed");
            if (change == "materialList")
            {
                // 2つ目のMaterialだけを替えます。Submeshより多いMaterialはBRGに載らないので、Submeshも2つにします。
                Mesh parts = Object.Instantiate(changed.GetComponent<MeshFilter>().sharedMesh);
                m_Objects.Add(parts);
                parts.subMeshCount = 2;
                parts.SetTriangles(new[] { 0, 1, 2 }, 1);
                changed.GetComponent<MeshFilter>().sharedMesh = parts;
                changed.sharedMaterials = new[] { source, source };
            }

            var other = new Material(source) { name = "Other Source" };
            var otherSidecar = new Material(sidecar) { name = "Other Sidecar", enableInstancing = true };
            m_Objects.Add(other);
            m_Objects.Add(otherSidecar);
            RadialBrgMaterialManifest manifest = CreateManifest(source, sidecar);
            var entry = new RadialBrgMaterialManifestEntry();
            entry.Initialize(other, otherSidecar, "other");
            manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry> { manifest.Entries[0], entry });
            SetManifest(manifest);
            ProcessBrgRebuild();
            RadialSceneBatchRendererService.ApplySourceChanges();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(2),
                "変えていなければ外さない");
            var backend = CameraTestBackend();

            switch (change)
            {
                case "shadow": changed.shadowCastingMode = ShadowCastingMode.ShadowsOnly; break;
                case "layer": changed.gameObject.layer = 2; break;
                case "mesh":
                    Mesh mesh = Object.Instantiate(changed.GetComponent<MeshFilter>().sharedMesh);
                    m_Objects.Add(mesh);
                    changed.GetComponent<MeshFilter>().sharedMesh = mesh;
                    break;
                case "material": changed.sharedMaterial = other; break;
                case "materialList": changed.sharedMaterials = new[] { source, other }; break;
                case "receiveShadows": changed.receiveShadows = false; break;
                case "renderingLayerMask": changed.renderingLayerMask = 2u; break;
            }

            RadialSceneBatchRendererService.ApplySourceChanges();

            Assert.That(CameraTestBackend(), Is.SameAs(backend), "全体の再構築はしない");
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(kept.forceRenderingOff, Is.True);
            Assert.That(changed.forceRenderingOff, Is.False);
            Assert.That(RadialSceneBatchRendererService.IsRendererWarpExcludedForTests(changed), Is.False,
                "通常の対数の描画が受け取る");

            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(2));
            Assert.That(changed.forceRenderingOff, Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// BRGが描いているRendererへ外からMaterialPropertyBlockを付けたら、通常の描画へ戻します。
        /// 再構築しても、値を持つ間はBRGへ戻しません。
        /// </summary>
        [Test]
        public void SourceChange_ExternalPropertyBlock_StaysNativeAcrossRebuild()
        {
            CreateRenderer(out MeshRenderer kept, out _, out Material source, out Material sidecar);
            MeshRenderer changed = CreateRendererSharing(kept, "Changed");
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", Color.magenta);
            changed.SetPropertyBlock(block);

            RadialSceneBatchRendererService.ApplySourceChanges();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(changed.forceRenderingOff, Is.False);

            LogAssert.Expect(LogType.Log, new Regex(
                @"\[Omni\]\[Scene BRG\] Changed has an external MaterialPropertyBlock",
                RegexOptions.CultureInvariant));
            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(changed.forceRenderingOff, Is.False);
            var restored = new MaterialPropertyBlock();
            changed.GetPropertyBlock(restored);
            Assert.That(restored.GetColor("_BaseColor"), Is.EqualTo(Color.magenta));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>BRGが描く最後の1つを外しても、失敗にせず通常の描画へ戻し、再構築で戻れます。</summary>
        [Test]
        public void SourceChange_LastResident_ReturnsToNativeWithoutFailure()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out Material source, out Material sidecar);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            renderer.gameObject.layer = 2;

            RadialSceneBatchRendererService.ApplySourceChanges();

            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.Zero);
            Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty);
            Assert.That(renderer.forceRenderingOff, Is.False);
            // 描く物が無い間も、見比べと更新は安全に続きます。
            RadialSceneBatchRendererService.ProcessPendingChanges();
            RadialSceneBatchRendererService.ApplySourceChanges();

            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(renderer.forceRenderingOff, Is.True);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// 明示登録のRendererは、持ち主がMarkDirtyで変更を知らせます。毎フレームMeshを替える月面岩を、
        /// 見比べで外してはいけません。
        /// </summary>
        [Test]
        public void SourceChange_RegisteredRenderer_KeepsResidentUntilOwnerNotifies()
        {
            CreateRenderer(out MeshRenderer renderer, out MeshFilter filter, out Material source, out Material sidecar);
            RadialBatchInstanceHandle registration = RadialBatchRendererRegistry.Register(renderer);
            try
            {
                SetManifest(CreateManifest(source, sidecar));
                ProcessBrgRebuild();
                Mesh mesh = Object.Instantiate(filter.sharedMesh);
                m_Objects.Add(mesh);
                filter.sharedMesh = mesh;

                RadialSceneBatchRendererService.ApplySourceChanges();

                Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
                Assert.That(renderer.forceRenderingOff, Is.True);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                RadialBatchRendererRegistry.Unregister(registration);
            }
        }

        /// <summary>実行中は、共有Materialの値の変更をBRGの描画へ写します。資産のsidecarは書き換えません。</summary>
        [Test]
        public void SourceChange_SharedMaterialValue_ReachesDrawMaterialWithoutWritingSidecar()
        {
            CreateRenderer(out MeshRenderer renderer, out _, out Material source, out Material sidecar);
            source.SetColor("_BaseColor", Color.white);
            sidecar.SetColor("_BaseColor", Color.white);
            SetManifest(CreateManifest(source, sidecar));
            RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(true);
            try
            {
                ProcessBrgRebuild();
                Material drawn = SingleDrawMaterial(renderer);
                Assert.That(drawn, Is.Not.SameAs(sidecar));
                Assert.That(drawn.shader, Is.SameAs(sidecar.shader));

                source.SetColor("_BaseColor", Color.red);
                source.SetFloat("_Smoothness", 0.125f);
                source.SetShaderPassEnabled("DepthOnly", false);
                RadialSceneBatchRendererService.ApplySourceChanges();

                Assert.That(SingleDrawMaterial(renderer), Is.SameAs(drawn));
                Assert.That(drawn.GetColor("_BaseColor"), Is.EqualTo(Color.red));
                Assert.That(drawn.GetFloat("_Smoothness"), Is.EqualTo(0.125f));
                Assert.That(drawn.GetShaderPassEnabled("DepthOnly"), Is.False);
                Assert.That(drawn.GetShaderPassEnabled("ShadowCaster"), Is.True);
                Assert.That(drawn.IsKeywordEnabled("DOTS_INSTANCING_ON"), Is.True);
                Assert.That(drawn.enableInstancing, Is.True);
                Assert.That(sidecar.GetColor("_BaseColor"), Is.EqualTo(Color.white));
                Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(false);
            }
        }

        /// <summary>
        /// 共有Materialの描く順番が変わったら通常の描画へ戻し、再構築で新しい順番のBRGへ戻します。Shaderが
        /// 替わったら、BRG用のMaterialは替わる前のShaderの物なので、再構築しても通常の描画のままにします。
        /// 通常の描画がOmniの複製を使うRendererでも、途中で複製と元が入れ替わっても同じです。
        /// </summary>
        [TestCase(false, "source")]
        [TestCase(true, "source")]
        [TestCase(false, "copyAfterChange")]
        [TestCase(true, "copyAfterChange")]
        [TestCase(true, "copyBeforeChange")]
        public void SourceChange_SharedMaterialIdentity_ReturnsItsRenderersToNative(bool changeShader, string assigned)
        {
            CreateRenderer(out MeshRenderer kept, out _, out Material source, out Material sidecar);
            string name = "Changed Source " + System.Guid.NewGuid().ToString("N");
            var other = new Material(source) { name = name };
            const System.Reflection.BindingFlags NonPublic = System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            object copies = typeof(RadialGlobalRenderSystem).GetField("s_RuntimeMaterialInstances", NonPublic).GetValue(null);
            Material CopyOfOther() =>
                (Material)copies.GetType().GetMethod("GetOrCreate", NonPublic).Invoke(copies, new object[] { other });
            var otherSidecar = new Material(sidecar) { name = "Changed Sidecar", enableInstancing = true };
            m_Objects.Add(other);
            m_Objects.Add(otherSidecar);
            MeshRenderer changed = CreateRendererSharing(kept, "Changed");
            changed.sharedMaterial = other;
            RadialBrgMaterialManifest manifest = CreateManifest(source, sidecar);
            var entry = new RadialBrgMaterialManifestEntry();
            entry.Initialize(other, otherSidecar, "other");
            var entries = new List<RadialBrgMaterialManifestEntry> { manifest.Entries[0], entry };
            manifest.ReplaceEntries(entries);
            SetManifest(manifest);
            RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(true);
            try
            {
                if (assigned == "copyBeforeChange")
                {
                    changed.sharedMaterial = CopyOfOther();
                }

                ProcessBrgRebuild();
                Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(2));

                if (changeShader)
                {
                    other.shader = Shader.Find("Universal Render Pipeline/Unlit");
                }
                else
                {
                    other.renderQueue = 2600;
                }

                RadialSceneBatchRendererService.ApplySourceChanges();
                Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
                Assert.That(kept.forceRenderingOff, Is.True);
                Assert.That(changed.forceRenderingOff, Is.False);

                if (changeShader)
                {
                    LogAssert.Expect(LogType.Log, new Regex(
                        "uses the Material \"" + name + "( \\(Omni Runtime\\))?\", which has no BRG Material",
                        RegexOptions.CultureInvariant));
                }

                if (assigned == "copyAfterChange")
                {
                    changed.sharedMaterial = CopyOfOther();
                }
                else
                {
                    changed.sharedMaterial = other;
                }

                // Playerは再構築のたびに対応表を作り直すので、替わった後のShaderで照合します。
                manifest.ReplaceEntries(entries);
                ProcessBrgRebuild();
                Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
                Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(changeShader ? 1 : 2));
                Assert.That(changed.forceRenderingOff, Is.EqualTo(!changeShader));
                if (!changeShader)
                {
                    Assert.That(SingleDrawMaterial(changed).renderQueue, Is.EqualTo(2600));
                }

                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                copies.GetType().GetMethod("DestroyAll", NonPublic).Invoke(copies, null);
                RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(false);
            }
        }

        /// <summary>
        /// 実行中に作ったMaterial（Renderer.materialの複製など）を使うRendererだけを通常の描画へ残し、
        /// 他のRendererのScene BRGは止めません。以前はScene全体のBRGが止まりました。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_UnpreparedMaterialAtRuntime_StaysNativeWithoutStoppingBrg()
        {
            CreateRenderer(out MeshRenderer kept, out _, out Material source, out Material sidecar);
            string name = "Runtime Made " + System.Guid.NewGuid().ToString("N");
            var made = new List<MeshRenderer>();
            for (int index = 0; index < 3; index++)
            {
                MeshRenderer renderer = CreateRendererSharing(kept, "Runtime Made User " + index);
                var material = new Material(source) { name = name };
                m_Objects.Add(material);
                renderer.sharedMaterial = material;
                made.Add(renderer);
            }

            SetManifest(CreateManifest(source, sidecar));
            // 同じ名前のMaterialは、何個あっても1回だけ知らせます。
            LogAssert.Expect(LogType.Log, new Regex(name, RegexOptions.CultureInvariant));
            RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(true);
            try
            {
                ProcessBrgRebuild();

                Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
                Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty);
                Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
                Assert.That(kept.forceRenderingOff, Is.True);
                foreach (MeshRenderer renderer in made)
                {
                    Assert.That(renderer.forceRenderingOff, Is.False);
                }

                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                RadialSceneBatchRendererService.SetPlayerRuntimeSimulationForTests(false);
            }
        }

        /// <summary>
        /// Submeshより多いMaterialは、通常の描画では最後のSubmeshへ重ねて描きます。BRGはSubmeshの数だけ描くので、
        /// そのRendererだけを通常の描画へ残します。以前は余ったMaterialが黙って消えました。
        /// </summary>
        [TestCase(1, 1, true)]
        [TestCase(1, 2, false)]
        [TestCase(2, 2, true)]
        [TestCase(2, 3, false)]
        public void ProcessPendingChanges_MoreMaterialsThanSubmeshes_StaysNative(
            int submeshes, int materials, bool batched)
        {
            CreateRenderer(out MeshRenderer kept, out MeshFilter filter, out Material source, out Material sidecar);
            string name = "Extra Material User " + System.Guid.NewGuid().ToString("N");
            MeshRenderer renderer = CreateRendererSharing(kept, name);
            var mesh = Object.Instantiate(filter.sharedMesh);
            m_Objects.Add(mesh);
            mesh.subMeshCount = submeshes;
            for (int index = 0; index < submeshes; index++)
            {
                mesh.SetTriangles(new[] { 0, 1, 2 }, index);
            }

            renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
            var list = new Material[materials];
            System.Array.Fill(list, source);
            renderer.sharedMaterials = list;
            SetManifest(CreateManifest(source, sidecar));
            if (!batched)
            {
                LogAssert.Expect(LogType.Log, new Regex(name + ".*more Materials than Submeshes",
                    RegexOptions.CultureInvariant));
            }

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(RadialSceneBatchRendererService.LastFailureReason, Is.Empty);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(batched ? 2 : 1));
            Assert.That(kept.forceRenderingOff, Is.True);
            Assert.That(renderer.forceRenderingOff, Is.EqualTo(batched));
            if (batched)
            {
                AssertDrawMaterials(renderer, sidecar, submeshes);
            }

            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// Unityは、Materialの無いSubmeshを描きません。BRGも同じ数だけ描きます。以前は最後のMaterialで余分に描きました。
        /// </summary>
        [TestCase(2, 1, false)]
        [TestCase(3, 2, false)]
        [TestCase(2, 1, true)]
        public void ProcessPendingChanges_FewerMaterialsThanSubmeshes_DrawsOnlyAssignedSubmeshes(
            int submeshes, int materials, bool registered)
        {
            CreateRenderer(out MeshRenderer renderer, out MeshFilter filter, out Material source, out Material sidecar);
            Mesh mesh = filter.sharedMesh;
            mesh.subMeshCount = submeshes;
            for (int index = 0; index < submeshes; index++)
            {
                mesh.SetTriangles(new[] { 0, 1, 2 }, index);
            }

            var list = new Material[materials];
            System.Array.Fill(list, source);
            renderer.sharedMaterials = list;
            SetManifest(CreateManifest(source, sidecar));
            RadialBatchInstanceHandle registration = registered ? RadialBatchRendererRegistry.Register(renderer) : default;
            try
            {
                ProcessBrgRebuild();
                Assert.That(renderer.forceRenderingOff, Is.True);
                AssertDrawMaterials(renderer, sidecar, materials);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                if (registered)
                {
                    RadialBatchRendererRegistry.Unregister(registration);
                }
            }
        }

        /// <summary>Materialを足したRendererは、次の再構築でも通常の描画のままです。戻せばBRGへ戻ります。</summary>
        [Test]
        public void SourceChange_ExtraMaterial_StaysNativeAcrossRebuildUntilRemoved()
        {
            CreateRenderer(out MeshRenderer kept, out _, out Material source, out Material sidecar);
            string name = "Extra Material Added " + System.Guid.NewGuid().ToString("N");
            MeshRenderer renderer = CreateRendererSharing(kept, name);
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(renderer.forceRenderingOff, Is.True);

            renderer.sharedMaterials = new[] { source, source };
            RadialSceneBatchRendererService.ApplySourceChanges();
            Assert.That(renderer.forceRenderingOff, Is.False);

            LogAssert.Expect(LogType.Log, new Regex(name + ".*more Materials than Submeshes",
                RegexOptions.CultureInvariant));
            ProcessBrgRebuild();
            Assert.That(renderer.forceRenderingOff, Is.False);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));

            renderer.sharedMaterials = new[] { source };
            ProcessBrgRebuild();
            Assert.That(renderer.forceRenderingOff, Is.True);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(2));
            LogAssert.NoUnexpectedReceived();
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

        /// <summary>同じ Mesh を共有していても、姿勢更新後に反転する resident だけが別の描画束に入ります。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void UpdateResidentData_WindingChanges_RepartitionsTheDrawBatch(bool useLogical)
        {
            CreateRenderer(out MeshRenderer changing, out _, out Material source, out Material sidecar);
            MeshRenderer unchanged = CreateRendererSharing(changing, "Unchanged Draw Winding");
            Omni.Logical.Transform logical = useLogical
                ? Omni.Logical.Transform.AddTo(changing.gameObject)
                : null;
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(changing, out var changingHandle), Is.True);
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(unchanged, out var unchangedHandle), Is.True);
            AssertBatchWinding(changingHandle.Slot, false);
            AssertBatchWinding(unchangedHandle.Slot, false);

            for (int sign = -1; sign <= 1; sign += 2)
            {
                if (logical != null)
                {
                    logical.LocalScale = Vector(sign == -1 ? "-1" : "1", "1", "1");
                }
                else
                {
                    changing.transform.localScale = new Vector3(sign, 1f, 1f);
                }

                RadialSceneBatchRendererService.ProcessPendingChanges();

                Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(changing, out var currentHandle), Is.True);
                Assert.That(currentHandle, Is.EqualTo(changingHandle));
                Assert.That(changing.forceRenderingOff, Is.True);
                AssertBatchWinding(changingHandle.Slot, sign < 0);
                AssertBatchWinding(unchangedHandle.Slot, false);
            }
        }

        private static void AssertBatchWinding(int slot, bool expected)
        {
            RadialSceneBatchBackend backend = CameraTestBackend();
            var residents = CameraBackendField<Unity.Collections.NativeArray<int>>(backend, "m_BatchInstanceIds");
            object batches = CameraBackendField<object>(backend, "m_Batches");
            System.Type batchesType = batches.GetType();
            int count = (int)batchesType.GetProperty("Length").GetValue(batches);
            var getBatch = batchesType.GetProperty("Item");
            for (int index = 0; index < count; index++)
            {
                object batch = getBatch.GetValue(batches, new object[] { index });
                System.Type type = batch.GetType();
                int first = (int)type.GetField("InstanceStart").GetValue(batch);
                int length = (int)type.GetField("InstanceCount").GetValue(batch);
                for (int i = first; i < first + length; i++)
                {
                    if (residents[i] == slot)
                    {
                        Assert.That((byte)type.GetField("FlipWinding").GetValue(batch) != 0, Is.EqualTo(expected),
                            $"Resident {slot} の描画束の向き");
                        return;
                    }
                }
            }

            Assert.Fail($"Resident {slot} は描画束に含まれていません。");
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

        /// <summary>
        /// 除外マーカー付きRendererは外部MPBを保持したまま通常描画へ残り、他Rendererの
        /// Scene BRG有効化を妨げません。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_ExcludedExternalPropertyBlock_KeepsNativeRenderer()
        {
            CreateRenderer(
                out MeshRenderer residentRenderer,
                out _,
                out Material source,
                out Material sidecar);
            MeshRenderer screens = DuplicateRenderer(residentRenderer, "Screens");
            var block = new MaterialPropertyBlock();
            block.SetFloat("_SwitchAnimation", 0.625f);
            screens.SetPropertyBlock(block);
            screens.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
            SetManifest(CreateManifest(source, sidecar));
            LogAssert.Expect(
                LogType.Log,
                new Regex(
                    @"\[Omni\]\[Scene BRG\] Screens is excluded by " +
                    nameof(RadialSceneBatchRendererExclusion),
                    RegexOptions.CultureInvariant));

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(
                RadialSceneBatchRendererService.ResidentInstanceCount,
                Is.EqualTo(1));
            Assert.That(residentRenderer.forceRenderingOff, Is.True);
            Assert.That(screens.forceRenderingOff, Is.False);
            var restored = new MaterialPropertyBlock();
            screens.GetPropertyBlock(restored);
            Assert.That(restored.GetFloat("_SwitchAnimation"), Is.EqualTo(0.625f));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>マーカーの有効状態に合わせてScene BRGと通常描画の所有権を移します。</summary>
        [Test]
        public void ProcessPendingChanges_ExclusionToggle_MovesRendererOwnership()
        {
            CreateRenderer(
                out MeshRenderer residentRenderer,
                out _,
                out Material source,
                out Material sidecar);
            MeshRenderer screens = DuplicateRenderer(residentRenderer, "Screens");
            RadialSceneBatchRendererExclusion exclusion =
                screens.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
            ulong screensEntityId = EntityId.ToULong(screens.GetEntityId());
            SetManifest(CreateManifest(source, sidecar));
            LogAssert.Expect(
                LogType.Log,
                new Regex(
                    @"\[Omni\]\[Scene BRG\] Screens is excluded by " +
                    nameof(RadialSceneBatchRendererExclusion),
                    RegexOptions.CultureInvariant));

            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(screens.forceRenderingOff, Is.False);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForEntityDiagnostics(
                    screensEntityId,
                    out _),
                Is.False,
                "除外RendererのEntity IDは現世代residentへ残しません。");

            exclusion.enabled = false;
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(2));
            Assert.That(screens.forceRenderingOff, Is.True);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForEntityDiagnostics(
                    screensEntityId,
                    out _),
                Is.True);

            exclusion.enabled = true;
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(screens.forceRenderingOff, Is.False);
            Assert.That(
                RadialSceneBatchRendererService.TryGetResidentHandleForEntityDiagnostics(
                    screensEntityId,
                    out _),
                Is.False,
                "再除外後の旧Entity IDはdraw packetへ到達できません。");
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>明示登録はScene保存マーカーより優先し、ランタイム生成Rendererを登録できます。</summary>
        [Test]
        public void ProcessPendingChanges_ExplicitRegistration_OverridesExclusionMarker()
        {
            CreateRenderer(
                out MeshRenderer renderer,
                out _,
                out Material source,
                out Material sidecar);
            renderer.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
            RadialBatchInstanceHandle registration =
                RadialBatchRendererRegistry.Register(renderer);
            try
            {
                SetManifest(CreateManifest(source, sidecar));
                ProcessBrgRebuild();

                Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
                Assert.That(
                    RadialSceneBatchRendererService.ResidentInstanceCount,
                    Is.EqualTo(1));
                Assert.That(renderer.forceRenderingOff, Is.True);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                RadialBatchRendererRegistry.Unregister(registration);
            }
        }
        /// <summary>
        /// Radial Shaderでも既知Omni値を持たないMPBは外部overrideとして扱い、BRGへ採用しません。
        /// そのRendererだけを通常描画へ残し、MPBを保持します。
        /// </summary>
        [Test]
        public void ProcessPendingChanges_RadialExternalPropertyBlock_StaysNativeWithoutBlockingActivation()
        {
            CreateRenderer(
                out MeshRenderer residentRenderer,
                out _,
                out Material source,
                out Material sidecar);
            Shader radialShader = Shader.Find(
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit");
            Assert.That(radialShader, Is.Not.Null);
            source.shader = radialShader;
            sidecar.shader = radialShader;
            MeshRenderer renderer = DuplicateRenderer(residentRenderer, "RadialExternal");
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", Color.cyan);
            renderer.SetPropertyBlock(block);
            SetManifest(CreateManifest(source, sidecar));
            LogAssert.Expect(
                LogType.Log,
                new Regex(
                    @"\[Omni\]\[Scene BRG\] RadialExternal has an external MaterialPropertyBlock",
                    RegexOptions.CultureInvariant));

            ProcessBrgRebuild();

            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(renderer.forceRenderingOff, Is.False);
            var restored = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(restored);
            Assert.That(restored.GetColor("_BaseColor"), Is.EqualTo(Color.cyan));
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>二番目のslotがDirectDrawなら全Rendererを通常描画へ残します。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DirectDraw_MixedSlotsRetainNativeAcrossReactivation(bool externalPropertyBlock)
        {
            CreateRenderer(out var resident, out _, out var source, out var sidecar);
            var native = DuplicateRenderer(resident, "DirectDraw tree");
            var tree = new Material(source) { name = "Tree" }; m_Objects.Add(tree);
            var clone = new Material(tree) { name = "Tree (Omni Runtime)" }; m_Objects.Add(clone);
            native.sharedMaterials = new[] { source, clone };
            if (externalPropertyBlock)
            {
                var block = new MaterialPropertyBlock(); block.SetColor("_BaseColor", Color.cyan);
                native.SetPropertyBlock(block);
            }
            var manifest = CreateManifest(source, sidecar);
            var entries = new List<RadialBrgMaterialManifestEntry>(manifest.Entries);
            var entry = new RadialBrgMaterialManifestEntry(); entry.Initialize(tree, null, "tree", true, "duplicate buffer");
            entries.Add(entry); manifest.ReplaceEntries(entries); SetManifest(manifest);
            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.IsActive, Is.True);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            Assert.That(native.forceRenderingOff, Is.False);
            Assert.That(resident.forceRenderingOff, Is.True);
            native.gameObject.SetActive(false); ProcessBrgRebuild();
            native.gameObject.SetActive(true); ProcessBrgRebuild();
            Assert.That(native.forceRenderingOff, Is.False);
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(1));
            if (externalPropertyBlock)
            {
                var preserved = new MaterialPropertyBlock(); native.GetPropertyBlock(preserved);
                Assert.That(preserved.GetColor("_BaseColor"), Is.EqualTo(Color.cyan));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UpdateResidentData_TinyLogicalChangeReachesGpu(bool scale)
        {
            CreateRenderer(out var renderer, out _, out var source, out var sidecar);
            var logical = Omni.Logical.Transform.AddTo(renderer.gameObject);
            logical.LocalPosition = Vector("1", "0", "0");
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            var backend = CameraTestBackend();
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(renderer,
                out var handle), Is.True);
            var layout = CameraBackendField<RadialSceneBatchGpuLayout>(backend, "m_Layout");
            var buffer = CameraBackendField<GraphicsBuffer>(backend, "m_Buffer");
            var words = new float[buffer.count * buffer.stride / sizeof(float)];
            int address = (scale ? layout.RadialBasisRow0Offset : layout.RadialTransformRelativeOffset)/4
                + 4*handle.Slot;
            buffer.GetData(words);
            float original = words[address];
            if (scale) logical.LocalScale = Vector("1.000001", "1", "1");
            else logical.LocalPosition = Vector("1.000001", "0", "0");
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(Omni.Logical.RenderPose.TryResolve(renderer.transform, out var pose), Is.True);
            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(Omni.Logical.Position3.Zero,
                in pose, out var expected), Is.True);
            float value = scale ? expected.BasisRow0.x : expected.RelativePositionMantissa.x;
            Assert.That(value, Is.Not.EqualTo(original));
            buffer.GetData(words);
            Assert.That(words[address], Is.EqualTo(value), "GPU resident must follow the changed float");
            if (scale)
                Assert.That(words[layout.RadialNormalRow0Offset/4 + 4*handle.Slot], Is.EqualTo(expected.NormalRow0.x));
        }

        // 共通の親を持つ物体だけでは、独立した階層から同時に届く変更を検査できない。
        [Test]
        public void NativeTransformChange_IndependentRootsUploadOnlyFinalMatrices()
        {
            const int count = 257;
            CreateRenderer(out var first, out _, out var source, out var sidecar);
            var roots = new MeshRenderer[count];
            for (int i = 0; i < count; i++)
            {
                var root = roots[i] = i == 0 ? first : CreateRendererSharing(first, "Independent");
                root.gameObject.isStatic = (i & 1) == 0;
                root.transform.localPosition = new Vector3(i, 0, 0);
            }
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            var backend = CameraTestBackend();
            var layout = CameraBackendField<RadialSceneBatchGpuLayout>(backend, "m_Layout");
            var buffer = CameraBackendField<GraphicsBuffer>(backend, "m_Buffer");
            var words = new float[buffer.count * buffer.stride / sizeof(float)];
            // 全件、離れたスロット、全件取り消しを同一フレームで繰り返す。
            foreach (int stride in new[] { 1, 17, 0, 2, 1, 0 })
            {
                int changed = 0;
                for (int i = count - 1; i >= 0; i--)
                {
                    var t = roots[i].transform;
                    Vector3 previous = t.localPosition;
                    t.localPosition = previous + Vector3.up * 100;
                    bool move = stride != 0 && i % stride == 0;
                    t.localPosition = move ? previous + new Vector3(0, i + 1, -1) : previous;
                    if (move) changed++;
                }
                RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                var stats = RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
                Assert.That(stats.RebuildCount, Is.Zero);
                Assert.That(stats.TransformUpdateCount, Is.EqualTo(changed));
                Assert.That(stats.BoundsUpdateCount, Is.EqualTo(changed));
                buffer.GetData(words);
                foreach (var root in roots)
                {
                    Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                        root, out var handle), Is.True);
                    // unity_ObjectToWorld は 3 個の float4 に格納し、末尾3要素が平行移動。
                    int p = layout.ObjectToWorldOffset / sizeof(float) + handle.Slot * 12 + 9;
                    Assert.That(new Vector3(words[p], words[p+1], words[p+2]),
                        Is.EqualTo(root.transform.position), $"stride={stride}, slot={handle.Slot}");
                }
            }
        }

        [Test]
        public void UpdateResidentData_StaticChildrenTrackParentAndSparseWrites()
            => CheckStaticChildren(false);

        // 10万個の全件移動と親移動だけで計128回。実測約2.3秒/回で通常の180秒を超える。
        [Test, Explicit("10万物体の計測専用"), Timeout(900000)]
        public void MeasureLargeStaticChildren()
        {
            // クラス名で選ぶと Explicit でも実行に入ります。計測の引数が無い実行は、合格にも失敗にもしません。
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-brgDirtyCount") < 0)
                Assert.Inconclusive("計測専用です。Unity の起動引数に -brgDirtyCount 100000 が必要です。");
            CheckStaticChildren(true);
        }

        private void CheckStaticChildren(bool large)
        {
            string[] args = System.Environment.GetCommandLineArgs();
            int option = System.Array.IndexOf(args, "-brgDirtyCount");
            int count = option < 0 ? 128 : int.Parse(args[option + 1]);
            Assert.That(count, Is.InRange(large ? 100000 : 4, large ? 100000 : 10000));
            int rounds = option < 0 ? 1 : 64;
            CreateRenderer(out var first, out _, out var source, out var sidecar);
            var root = new GameObject("Shared logical parent");
            SceneManager.MoveGameObjectToScene(root, m_TestScene);
            m_Objects.Add(root);
            var parent = Omni.Logical.Transform.AddTo(root);
            var children = new Transform[count];
            for (int i = 0; i < count; i++)
            {
                var renderer = i == 0 ? first : CreateRendererSharing(first, "Child");
                children[i] = renderer.transform;
                children[i].SetParent(root.transform, false);
                children[i].localPosition = Vector3.forward * (i % 100);
                renderer.gameObject.isStatic = (i & 1) == 0;
            }
            SetManifest(CreateManifest(source, sidecar));
            ProcessBrgRebuild();
            Assert.That(RadialSceneBatchRendererService.ResidentInstanceCount, Is.EqualTo(count));
            var backend = CameraTestBackend();
            backend.ProbeContiguousRadialUpload = System.Array.IndexOf(args, "-brgDirtyBaseline") < 0;
            foreach (int moved in new[] { 0, 1, count / 4, count, -1 })
            {
                var ticks = new long[rounds];
                long gc = 0;
                int uploads = 0;
                long bytes = 0, calls = 0, matrices = 0, flags = 0, radial = 0, complete = 0;
                for (int frame = -2; frame < rounds; frame++)
                {
                    if (moved == -1)
                        parent.LocalPosition = Vector((frame + 4).ToString(), "0", "0");
                    for (int i = 0; i < moved; i++)
                        children[i].localPosition += Vector3.right;
                    RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();
                    int before = RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics;
                    backend.Cost = default;
                    backend.MeasureRelativeCost = true;
                    long allocated = System.GC.GetAllocatedBytesForCurrentThread();
                    long start = System.Diagnostics.Stopwatch.GetTimestamp();
                    try { RadialSceneBatchRendererService.ProcessPendingChanges(); }
                    finally { backend.MeasureRelativeCost = false; }
                    long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - start;
                    long delta = System.GC.GetAllocatedBytesForCurrentThread() - allocated;
                    var d = RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics;
                    Assert.That(d.RebuildCount, Is.Zero);
                    int expected = moved < 0 ? count : moved;
                    Assert.That(RadialSceneBatchRendererService.PoseResolutionCountForDiagnostics - before,
                        Is.EqualTo(expected), $"moved={moved}, frame={frame}");
                    Assert.That(d.GpuUploadResidentCount, Is.GreaterThanOrEqualTo(expected));
                    if (expected <= 1) Assert.That(d.GpuUploadResidentCount, Is.EqualTo(expected));
                    if (frame < 0) continue;
                    var cost = backend.Cost;
                    matrices += cost.ScannedTransforms;
                    flags += cost.ScannedFlags;
                    radial += cost.ScannedRadial;
                    calls += cost.ResidentCalls;
                    bytes += cost.ResidentBytes;
                    complete += cost.Complete;
                    ticks[frame] = elapsed;
                    gc += delta;
                    uploads += (int)d.GpuUploadResidentCount;
                }
                if (option >= 0)
                {
                    TestContext.WriteLine($"DirtyWork n={count} moved={moved} rounds={rounds} matrices={matrices} flags={flags} radial={radial} bytes={bytes} calls={calls} complete={complete}");
                    TestContext.WriteLine($"DirtyStudy n={count} moved={moved} hz={System.Diagnostics.Stopwatch.Frequency} gc={gc} uploads={uploads} ticks={string.Join(",", ticks)}");
                }
            }

            // 計時後、連続領域更新を2台のカメラから同期読出しで照合する。
            if (!backend.ProbeContiguousRadialUpload || count < 128 || count > 1000) return;
            var layout = CameraBackendField<RadialSceneBatchGpuLayout>(backend, "m_Layout");
            Assert.That(count * 2, Is.GreaterThanOrEqualTo(layout.InstanceCapacity));
            var centers = new[] { new Omni.Logical.Position3(Vector("1","2","3")),
                new Omni.Logical.Position3(Vector("100","0","0")) };
            int[] cameraSlots = {
                PublishCameraForResidentTest(backend, CreateCameraForResidentTest(), centers[0], true),
                PublishCameraForResidentTest(backend, CreateCameraForResidentTest(), centers[1], true)
            };
            parent.LocalScale = Vector("2","3","4");
            parent.LocalPosition = Vector("123.001","10","20");
            children[0].Translate(Vector3.up);
            RadialSceneBatchRendererService.ResetResidentDiagnosticsForTests();
            RadialSceneBatchRendererService.ProcessPendingChanges();
            Assert.That(RadialSceneBatchRendererService.ResidentDiagnosticsForDiagnostics.FullGpuUploadCount,
                Is.Zero, "Dense logical changes can use one range per array.");
            var buffer = CameraBackendField<GraphicsBuffer>(backend, "m_Buffer");
            var words = new float[buffer.count * buffer.stride / sizeof(float)];
            buffer.GetData(words);
            foreach (var child in children)
            {
                Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                    child.GetComponent<MeshRenderer>(), out var handle), Is.True);
                Assert.That(Omni.Logical.RenderPose.TryResolve(child, out var pose), Is.True);
                for (int i=0; i<cameraSlots.Length; i++)
                {
                    Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(centers[i], pose, out var expected), Is.True);
                    int p = layout.GetCameraRelativeTransformRelativeOffset(cameraSlots[i])/4 + handle.Slot*4;
                    int e = layout.GetCameraRelativeTransformExponentsOffset(cameraSlots[i])/4 + handle.Slot*4;
                    var m = expected.RelativePositionMantissa;
                    Assert.That(new Vector3(words[p], words[p+1], words[p+2]), Is.EqualTo(new Vector3(m.x,m.y,m.z)));
                    Assert.That(words[e], Is.EqualTo((float)expected.RelativePositionExponent));
                    Assert.That(words[e+1], Is.EqualTo((float)expected.BasisExponent));
                }
            }
        }

        private static Material SingleDrawMaterial(MeshRenderer renderer)
        {
            Assert.That(RadialSceneBatchRendererService.TryGetResidentHandleForDiagnostics(
                renderer, out RadialSceneResidentHandle handle), Is.True);
            Material found = null;
            foreach (object reference in CameraBackendField<System.Collections.IEnumerable>(
                CameraTestBackend(), "m_DrawReferences"))
            {
                System.Type type = reference.GetType();
                if ((int)type.GetField("ResidentIndex").GetValue(reference) != handle.Slot)
                {
                    continue;
                }

                Assert.That(found, Is.Null, "描く材質は1つ");
                found = (Material)type.GetField("Material").GetValue(reference);
            }

            Assert.That(found, Is.Not.Null);
            return found;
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
