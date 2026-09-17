using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.BatchRendering;
using Omni.Saturn;
using Unity.Collections;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Saturn.Gpu.Tests
{
    /// <summary>
    /// Windows + URPの実GPUで、Builder生成済みSaturn SceneのBRG実描画を検証します。
    /// GPU非対応、Shader未対応、BRG縮退はいずれもskipせず失敗として扱います。
    /// </summary>
    public sealed class SaturnGpuPlayModeTests
    {
        private const string SaturnScenePath = "Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity";
        private const string BrgShaderName = "Omni/Radial/BRG Particle";
        private const int RenderWidth = 320;
        private const int RenderHeight = 180;
        private const double VerificationSequenceTime = 118.0;

        private static readonly FieldInfo ParticleMaterialField = typeof(SaturnRingRenderer).GetField(
            "m_ParticleMaterial", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ParticleMeshField = typeof(SaturnRingRenderer).GetField(
            "m_ParticleMesh", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo CamerasField = typeof(SaturnRingRenderer).GetField(
            "m_Cameras", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>
        /// Builder配線のMaterial／DOTS layoutを確認し、A→B→Aの実描画でCamera別BRG資源の分離を検証します。
        /// </summary>
        [UnityTest]
        [Category("GPU")]
        public IEnumerator BuilderGeneratedScene_RendersActiveBrgAcrossCameraAtoBtoA()
        {
            AssertRealWindowsUrpGpu();
            yield return LoadSaturnScene();
            yield return null;

            Scene scene = SceneManager.GetSceneByPath(SaturnScenePath);
            Assert.That(scene.IsValid() && scene.isLoaded, Is.True,
                $"Builder生成済みSaturn SceneをPlayModeで読み込めません: {SaturnScenePath}");

            SaturnDirector director = FindInScene<SaturnDirector>(scene);
            SaturnRingRenderer ringRenderer = FindInScene<SaturnRingRenderer>(scene);
            Camera cameraA = FindMainCamera(scene);
            Assert.That(director, Is.Not.Null, "SaturnDirectorがSceneにありません。");
            Assert.That(ringRenderer, Is.Not.Null, "SaturnRingRendererがSceneにありません。");
            Assert.That(cameraA, Is.Not.Null, "Saturn SceneのMain Cameraがありません。");
            Assert.That(director.TryInitialize(out string initializationError), Is.True,
                $"SaturnDirectorの初期化に失敗しました: {initializationError}");
            Assert.That(director.SeekAndEvaluate(VerificationSequenceTime), Is.True,
                $"SequenceTime={VerificationSequenceTime} のFrameState適用に失敗しました: {director.LastError}");

            AssertBrgMaterialAndDotsLayout(ringRenderer);
            Assert.That(ringRenderer.Definition, Is.Not.Null, "SaturnRingRendererのCore Definitionが未初期化です。");
            Assert.That(ringRenderer.Definition.ResidentParticleCount, Is.EqualTo(1000000),
                "GPU比較のSceneはResident 100万粒子固定でなければなりません。");

            Camera[] originalCameras = ReadConfiguredCameras(ringRenderer);
            RenderTexture originalTargetA = cameraA.targetTexture;
            DepthTextureMode originalDepthModeA = cameraA.depthTextureMode;
            bool originalEnabledA = cameraA.enabled;
            RenderTexture targetA = null;
            RenderTexture targetB = null;
            GameObject cameraBObject = null;

            try
            {
                targetA = CreateColorAndDepthTarget("SaturnGpuCameraA");
                targetB = CreateColorAndDepthTarget("SaturnGpuCameraB");
                cameraBObject = new GameObject("Saturn GPU Test Camera B");
                Camera cameraB = cameraBObject.AddComponent<Camera>();
                cameraB.CopyFrom(cameraA);
                cameraB.transform.position = cameraA.transform.position + (cameraA.transform.right * 0.65f);
                cameraB.transform.rotation = cameraA.transform.rotation;
                cameraB.clearFlags = CameraClearFlags.SolidColor;
                cameraB.backgroundColor = cameraA.backgroundColor;
                cameraB.targetTexture = targetB;
                cameraB.depthTextureMode |= DepthTextureMode.Depth;
                cameraB.depth = cameraA.depth + 1.0f;
                cameraB.enabled = false;
                UniversalAdditionalCameraData cameraBData = cameraBObject.AddComponent<UniversalAdditionalCameraData>();
                cameraBData.renderPostProcessing = false;

                cameraA.targetTexture = targetA;
                cameraA.depthTextureMode |= DepthTextureMode.Depth;
                cameraA.enabled = true;
                WriteConfiguredCameras(ringRenderer, new[] { cameraA, cameraB });
                ringRenderer.SetCullingMode(SaturnRingCullingMode.Omni);
                ringRenderer.SetResidencyMode(SaturnRingResidencyMode.Resident);
                Assert.That(director.SeekAndEvaluate(VerificationSequenceTime), Is.True,
                    "Camera A描画前のSaturn FrameState再適用に失敗しました。");

                yield return WaitForRenderedFrame();
                RadialBatchViewKey keyA = RadialBatchViewKey.FromCamera(cameraA);
                Assert.That(keyA.IsValid, Is.True, "Camera AのRadial view keyが無効です。");
                Assert.That(RadialViewRegistry.TryGetCurrent(keyA.Value, out Omni.Rendering.Radial.ViewSnapshot snapshotAFirst), Is.True,
                    "Camera Aの現在フレームRadialViewSnapshotがありません。");
                Assert.That(snapshotAFirst.IsBatchCameraView, Is.True,
                    "Camera AのRadialViewSnapshotがBRG向けCamera viewとして有効ではありません。");
                Assert.That(snapshotAFirst.ViewKey, Is.EqualTo(keyA.Value), "Camera AのSnapshot view keyが一致しません。");
                Assert.That(ringRenderer.TryCaptureViewDiagnostics(cameraA, true, out SaturnRingViewDiagnosticsSnapshot diagnosticsAFirst), Is.True,
                    "Camera A初回描画のBRG view diagnosticsを同一revisionで取得できませんでした。");
                AssertViewDiagnosticsMatchesRadialSnapshot(
                    diagnosticsAFirst,
                    snapshotAFirst,
                    keyA,
                    "Camera A初回");
                AssertActiveBrgAndVisibleOutput(ringRenderer, 1);

                cameraA.enabled = false;
                cameraB.enabled = true;
                yield return WaitForRenderedFrame();
                RadialBatchViewKey keyB = RadialBatchViewKey.FromCamera(cameraB);
                Assert.That(keyB.IsValid, Is.True, "Camera BのRadial view keyが無効です。");
                Assert.That(keyB.Value, Is.Not.EqualTo(keyA.Value), "AとBで同じRadial view keyを共有しています。");
                Assert.That(RadialViewRegistry.TryGetCurrent(keyB.Value, out Omni.Rendering.Radial.ViewSnapshot snapshotB), Is.True,
                    "Camera Bの現在フレームRadialViewSnapshotがありません。");
                Assert.That(snapshotB.IsBatchCameraView, Is.True,
                    "Camera BのRadialViewSnapshotがBRG向けCamera viewとして有効ではありません。");
                Assert.That(snapshotB.ViewKey, Is.EqualTo(keyB.Value), "Camera BのSnapshot view keyが一致しません。");
                Assert.That(ringRenderer.TryCaptureViewDiagnostics(cameraB, true, out SaturnRingViewDiagnosticsSnapshot diagnosticsB), Is.True,
                    "Camera B描画のBRG view diagnosticsを同一revisionで取得できませんでした。");
                AssertViewDiagnosticsMatchesRadialSnapshot(
                    diagnosticsB,
                    snapshotB,
                    keyB,
                    "Camera B");
                Assert.That(diagnosticsB.ViewKey, Is.Not.EqualTo(diagnosticsAFirst.ViewKey),
                    "Camera AとBが同じBRG view diagnostics keyを共有しています。");
                Assert.That(RadialViewRegistry.TryGetLatest(snapshotAFirst.ViewId, out Omni.Rendering.Radial.ViewSnapshot latestAAfterB), Is.True,
                    "Camera B描画後にCamera Aの登録済みSnapshotを保持できませんでした。");
                Assert.That(latestAAfterB.ViewKey, Is.EqualTo(keyA.Value), "Camera B描画がCamera Aのview keyを上書きしました。");
                Assert.That(latestAAfterB.CameraInstanceId, Is.EqualTo(snapshotAFirst.CameraInstanceId),
                    "Camera B描画がCamera AのCamera identityを上書きしました。");
                Assert.That(ringRenderer.TryCaptureViewDiagnostics(cameraA, true, out SaturnRingViewDiagnosticsSnapshot diagnosticsAAfterB), Is.True,
                    "Camera B描画後にCamera AのBRG view diagnosticsを保持できませんでした。");
                AssertEquivalentViewDiagnostics(
                    diagnosticsAFirst,
                    diagnosticsAAfterB,
                    requireSameRevision: true,
                    "Camera B描画後のCamera A");

                cameraB.enabled = false;
                cameraA.enabled = true;
                yield return WaitForRenderedFrame();
                Assert.That(RadialViewRegistry.TryGetCurrent(keyA.Value, out Omni.Rendering.Radial.ViewSnapshot snapshotASecond), Is.True,
                    "A→B→Aの最終A描画で現在フレームSnapshotを取得できませんでした。");
                Assert.That(snapshotASecond.ViewKey, Is.EqualTo(keyA.Value), "最終A描画でBのview keyが混入しました。");
                Assert.That(snapshotASecond.ViewId, Is.EqualTo(snapshotAFirst.ViewId), "最終A描画でAのview IDが変化しました。");
                Assert.That(snapshotASecond.CameraInstanceId, Is.EqualTo(snapshotAFirst.CameraInstanceId),
                    "最終A描画でAのCamera identityが変化しました。");
                Assert.That(snapshotASecond.FrameRevision, Is.GreaterThan(snapshotAFirst.FrameRevision),
                    "最終A描画でRadialViewSnapshot revisionが更新されませんでした。");
                Assert.That(ringRenderer.TryCaptureViewDiagnostics(cameraA, true, out SaturnRingViewDiagnosticsSnapshot diagnosticsASecond), Is.True,
                    "最終A描画のBRG view diagnosticsを同一revisionで取得できませんでした。");
                AssertViewDiagnosticsMatchesRadialSnapshot(
                    diagnosticsASecond,
                    snapshotASecond,
                    keyA,
                    "Camera A最終");
                Assert.That(diagnosticsASecond.FrameRevision, Is.GreaterThan(diagnosticsAFirst.FrameRevision),
                    "最終A描画でBRG view diagnostics revisionが更新されませんでした。");
                AssertEquivalentViewDiagnostics(
                    diagnosticsAFirst,
                    diagnosticsASecond,
                    requireSameRevision: false,
                    "Camera AのA→B→A比較");
                Assert.That(RadialViewRegistry.TryGetLatest(snapshotB.ViewId, out Omni.Rendering.Radial.ViewSnapshot latestBAfterA), Is.True,
                    "最終A描画後にCamera BのSnapshotを保持できませんでした。");
                Assert.That(latestBAfterA.ViewKey, Is.EqualTo(keyB.Value), "最終A描画がCamera Bのview keyを上書きしました。");
                Assert.That(ringRenderer.TryCaptureViewDiagnostics(cameraB, true, out SaturnRingViewDiagnosticsSnapshot diagnosticsBAfterA), Is.True,
                    "最終A描画後にCamera BのBRG view diagnosticsを保持できませんでした。");
                AssertEquivalentViewDiagnostics(
                    diagnosticsB,
                    diagnosticsBAfterA,
                    requireSameRevision: true,
                    "最終A描画後のCamera B");

                AssertActiveBrgAndVisibleOutput(ringRenderer, 2);
                AssertRenderTextureHasFiniteColorAndDepth(targetA, cameraA.backgroundColor, "Camera A");
                AssertRenderTextureHasFiniteColorAndDepth(targetB, cameraB.backgroundColor, "Camera B");
            }
            finally
            {
                if (ringRenderer != null)
                {
                    WriteConfiguredCameras(ringRenderer, originalCameras);
                }

                if (cameraA != null)
                {
                    cameraA.targetTexture = originalTargetA;
                    cameraA.depthTextureMode = originalDepthModeA;
                    cameraA.enabled = originalEnabledA;
                }

                if (cameraBObject != null)
                {
                    UnityEngine.Object.Destroy(cameraBObject);
                }

                ReleaseTarget(targetA);
                ReleaseTarget(targetB);
                RadialViewRegistry.ClearAll();
            }
        }

        private static void AssertRealWindowsUrpGpu()
        {
            Assert.That(
                Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer,
                Is.True,
                $"Saturn GPU suiteはWindows実機GPU専用です。現在のplatform: {Application.platform}");
            Assert.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(GraphicsDeviceType.Null),
                "Null Graphics DeviceではGPU suiteを実行できません。");
            Assert.That(SystemInfo.supportsInstancing, Is.True,
                "このGPUはinstancingをサポートしないためBRGを検証できません。");
            Assert.That(SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf), Is.True,
                "このGPUは検証用ARGBHalf RenderTextureをサポートしません。");
            Assert.That(GraphicsSettings.currentRenderPipeline, Is.Not.Null,
                "URP Render Pipeline Assetが有効ではありません。");
            Assert.That(GraphicsSettings.currentRenderPipeline.GetType().FullName,
                Does.Contain("UniversalRenderPipelineAsset"),
                $"URP以外のRender PipelineでGPU suiteを実行しました: {GraphicsSettings.currentRenderPipeline.GetType().FullName}");
        }

        private static IEnumerator LoadSaturnScene()
        {
#if UNITY_EDITOR
            AsyncOperation operation = EditorSceneManager.LoadSceneAsyncInPlayMode(
                SaturnScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            Assert.That(operation, Is.Not.Null,
                $"Saturn SceneのLoadSceneAsyncが開始できませんでした: {SaturnScenePath}");
            while (!operation.isDone)
            {
                yield return null;
            }
#else
            Assert.Fail("Saturn GPU suite requires Editor PlayMode because the Saturn scene is not added to Build Settings.");
            yield break;
#endif
        }

        private static IEnumerator WaitForRenderedFrame()
        {
            yield return null;
            yield return new WaitForEndOfFrame();
        }

        private static T FindInScene<T>(Scene scene) where T : Component
        {
            T[] candidates = UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Exclude);
            for (int index = 0; index < candidates.Length; index++)
            {
                T candidate = candidates[index];
                if (candidate != null && candidate.gameObject.scene.handle == scene.handle)
                {
                    return candidate;
                }
            }

            return null;
        }

        private static Camera FindMainCamera(Scene scene)
        {
            Camera[] cameras = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude);
            for (int index = 0; index < cameras.Length; index++)
            {
                Camera camera = cameras[index];
                if (camera != null && camera.gameObject.scene.handle == scene.handle && camera.CompareTag("MainCamera"))
                {
                    return camera;
                }
            }

            return null;
        }

        private static void AssertBrgMaterialAndDotsLayout(SaturnRingRenderer ringRenderer)
        {
            Assert.That(ParticleMaterialField, Is.Not.Null, "SaturnRingRendererのBRG Material配線を確認できません。");
            Assert.That(ParticleMeshField, Is.Not.Null, "SaturnRingRendererのBRG Mesh配線を確認できません。");
            Material material = ParticleMaterialField.GetValue(ringRenderer) as Material;
            Mesh mesh = ParticleMeshField.GetValue(ringRenderer) as Mesh;
            Assert.That(material, Is.Not.Null, "BuilderがSaturnRingRendererへBRG Materialを配線していません。");
            Assert.That(mesh, Is.Not.Null, "BuilderがSaturnRingRendererへBRG particle meshを配線していません。");
            Assert.That(mesh.vertexCount, Is.GreaterThan(0), "BRG particle meshに頂点がありません。");
            Assert.That(mesh.subMeshCount, Is.GreaterThan(0), "BRG particle meshにsubmeshがありません。");
            Assert.That(material.shader, Is.Not.Null, "BRG MaterialにShaderがありません。");
            Assert.That(material.shader.name, Is.EqualTo(BrgShaderName), "BRG Materialが専用Shaderを参照していません。");
            Assert.That(material.shader.isSupported, Is.True, "BRG Particle Shaderが現在のGPUでサポートされません。");
            Assert.That(material.HasProperty("_RadialBrgInnerRadius"), Is.True, "BRG Materialにリング半径プロパティがありません。");
            Assert.That(material.HasProperty("_RadialBrgMissionTime"), Is.True, "BRG Materialに時刻プロパティがありません。");
            Assert.That(RadialBrgGpuLayout.IsHeaderLayoutValid(), Is.True, "BRG view headerのbyte layoutが不一致です。");
            Assert.That(RadialBrgGpuLayout.ParticleRecordByteSize, Is.EqualTo(32), "BRG particle recordは32 byte固定でなければなりません。");
            Assert.That(RadialBrgGpuLayout.HeaderByteSize, Is.EqualTo(208), "BRG view headerは208 byte固定でなければなりません。");
            Assert.That(RadialBrgGpuLayout.MetadataCount, Is.EqualTo(8), "BRG DOTS metadataは8件でなければなりません。");
            Assert.That(RadialBrgGpuLayout.OrbitLocalToWorldOffset, Is.EqualTo(144U), "OrbitLocalToWorldのmetadata offsetが不正です。");

            NativeArray<MetadataValue> metadata = new NativeArray<MetadataValue>(
                RadialBrgGpuLayout.MetadataCount,
                Allocator.Temp,
                NativeArrayOptions.UninitializedMemory);
            try
            {
                RadialBrgGpuLayout.WriteMetadata(metadata);
                uint[] expectedOffsets = { 0U, 64U, 80U, 96U, 112U, 128U, 144U, 208U };
                for (int index = 0; index < expectedOffsets.Length; index++)
                {
                    Assert.That(metadata[index].Value, Is.EqualTo(expectedOffsets[index]),
                        $"DOTS metadata[{index}]のRawBuffer offsetが不正です。");
                }
            }
            finally
            {
                metadata.Dispose();
            }
        }

        private static Camera[] ReadConfiguredCameras(SaturnRingRenderer ringRenderer)
        {
            Assert.That(CamerasField, Is.Not.Null, "SaturnRingRendererのCamera配線を確認できません。");
            return CamerasField.GetValue(ringRenderer) as Camera[];
        }

        private static void WriteConfiguredCameras(SaturnRingRenderer ringRenderer, Camera[] cameras)
        {
            Assert.That(CamerasField, Is.Not.Null, "SaturnRingRendererのCamera配線を更新できません。");
            CamerasField.SetValue(ringRenderer, cameras);
        }

        private static RenderTexture CreateColorAndDepthTarget(string targetName)
        {
            var target = new RenderTexture(RenderWidth, RenderHeight, 24, RenderTextureFormat.ARGBHalf)
            {
                name = targetName,
                useMipMap = false,
                autoGenerateMips = false
            };
            Assert.That(target.Create(), Is.True, $"検証用RenderTextureを作成できません: {targetName}");
            Assert.That(target.depth, Is.GreaterThanOrEqualTo(16),
                $"検証用RenderTextureに有効なdepth attachmentがありません: {targetName}");
            return target;
        }

        private static void AssertActiveBrgAndVisibleOutput(SaturnRingRenderer ringRenderer, int expectedViewCount)
        {
            Assert.That(ringRenderer.BatchBackendState, Is.EqualTo(RadialBatchBackendState.Active),
                $"BRG backendがActiveではありません: {ringRenderer.BatchBackendState}; {ringRenderer.LastFailureReason}");
            Assert.That(ringRenderer.RuntimeState, Is.EqualTo(SaturnRingRuntimeState.Active),
                $"SaturnRingRendererがActiveではありません: {ringRenderer.RuntimeState}; {ringRenderer.LastFailureReason}");
            Assert.That(ringRenderer.BackendName, Is.EqualTo("BRG"),
                $"MacroOnlyまたは別backendへ縮退しています: {ringRenderer.BackendName}; {ringRenderer.LastFailureReason}");

            SaturnRingRuntimeCounters counters = ringRenderer.CaptureRuntimeCounters(true);
            long residentCount = ringRenderer.Definition.ResidentParticleCount;
            long maximumVisibleCount = residentCount * expectedViewCount;
            Assert.That(counters.DrawCommandCount, Is.GreaterThan(0L), "BRG direct draw commandが生成されませんでした。");
            Assert.That(counters.VisibleInstanceCount, Is.GreaterThan(0L), "BRGに可視instance IDが渡されませんでした。");
            Assert.That(counters.VisibleInstanceCount, Is.LessThanOrEqualTo(maximumVisibleCount),
                "可視instance ID数がResident数とCamera view数の上限を超えています。");
            Assert.That(counters.InstanceWriteCount, Is.EqualTo(counters.VisibleInstanceCount),
                "BRG instance write数と可視instance ID数が一致しません。");
            Assert.That(counters.FrustumVisibleCount, Is.GreaterThanOrEqualTo(counters.VisibleInstanceCount),
                "可視instance ID数が錐台通過数を超えています。");
            Assert.That(counters.CullingCandidateCount, Is.GreaterThanOrEqualTo(counters.FrustumVisibleCount),
                "錐台通過数がカリング候補数を超えています。");
            Assert.That(counters.MacroOnlyCount, Is.EqualTo(0L), "GPUテスト中にMacroOnlyへ縮退しました。");
        }

        /// <summary>
        /// GPU比較でview別診断値とRadial Snapshotの同一revision契約を照合します。
        /// </summary>
        private static void AssertViewDiagnosticsMatchesRadialSnapshot(
            SaturnRingViewDiagnosticsSnapshot diagnostics,
            Omni.Rendering.Radial.ViewSnapshot radialSnapshot,
            RadialBatchViewKey expectedViewKey,
            string context)
        {
            Assert.That(diagnostics.IsRevisionSynchronized, Is.True,
                $"{context}のBRG culling、direct draw、RadialViewSnapshotのrevisionが同期していません。");
            Assert.That(diagnostics.ViewKey, Is.EqualTo(expectedViewKey.Value),
                $"{context}のBRG diagnostics view keyがCamera view keyと一致しません。");
            Assert.That(diagnostics.FrameRevision, Is.EqualTo(radialSnapshot.FrameRevision),
                $"{context}のBRG diagnostics revisionがRadialViewSnapshotと一致しません。");
            Assert.That(diagnostics.UnityFrameIndex, Is.EqualTo(radialSnapshot.UnityFrameIndex),
                $"{context}のBRG diagnostics Unity frameがRadialViewSnapshotと一致しません。");
            Assert.That(diagnostics.NearClip, Is.EqualTo(radialSnapshot.NearClip),
                $"{context}の論理near clipがRadialViewSnapshotと一致しません。");
            Assert.That(diagnostics.FarClip, Is.EqualTo(radialSnapshot.FarClip),
                $"{context}の論理far clipがRadialViewSnapshotと一致しません。");
            Assert.That(diagnostics.RenderNearClip, Is.EqualTo(radialSnapshot.RenderNearClip),
                $"{context}の描画near clipがRadialViewSnapshotと一致しません。");
            Assert.That(diagnostics.RenderFarClip, Is.EqualTo(radialSnapshot.RenderFarClip),
                $"{context}の描画far clipがRadialViewSnapshotと一致しません。");
            Assert.That(diagnostics.IsRadialActive, Is.EqualTo(radialSnapshot.IsRadialActive),
                $"{context}のRadial active状態がRadialViewSnapshotと一致しません。");
            Assert.That(diagnostics.IsFailOpen, Is.EqualTo(radialSnapshot.IsFailOpen),
                $"{context}のfail-open状態がRadialViewSnapshotと一致しません。");
            Assert.That(diagnostics.DirectDrawCommandCount, Is.EqualTo(1),
                $"{context}のBRG callbackが実出力したdirect draw command数が1ではありません。");
            AssertCullingMetricsAreInternallyConsistent(diagnostics.Metrics, context);
        }

        /// <summary>
        /// A→B→Aの前後で非描画viewの診断値、または同一時刻の再描画結果を照合します。
        /// </summary>
        private static void AssertEquivalentViewDiagnostics(
            SaturnRingViewDiagnosticsSnapshot expected,
            SaturnRingViewDiagnosticsSnapshot actual,
            bool requireSameRevision,
            string context)
        {
            Assert.That(actual.ViewKey, Is.EqualTo(expected.ViewKey),
                $"{context}でBRG diagnostics view keyが変化しました。");
            if (requireSameRevision)
            {
                Assert.That(actual.FrameRevision, Is.EqualTo(expected.FrameRevision),
                    $"{context}で非描画CameraのBRG diagnostics revisionが変化しました。");
                Assert.That(actual.UnityFrameIndex, Is.EqualTo(expected.UnityFrameIndex),
                    $"{context}で非描画CameraのBRG diagnostics Unity frameが変化しました。");
            }

            Assert.That(actual.VisibleIdFingerprint, Is.EqualTo(expected.VisibleIdFingerprint),
                $"{context}で可視ID fingerprintが変化しました。");
            Assert.That(actual.VisibleInstanceCount, Is.EqualTo(expected.VisibleInstanceCount),
                $"{context}で可視instance ID数が変化しました。");
            Assert.That(actual.NearClip, Is.EqualTo(expected.NearClip),
                $"{context}で論理near clipが変化しました。");
            Assert.That(actual.FarClip, Is.EqualTo(expected.FarClip),
                $"{context}で論理far clipが変化しました。");
            Assert.That(actual.RenderNearClip, Is.EqualTo(expected.RenderNearClip),
                $"{context}で描画near clipが変化しました。");
            Assert.That(actual.RenderFarClip, Is.EqualTo(expected.RenderFarClip),
                $"{context}で描画far clipが変化しました。");
            Assert.That(actual.DirectDrawCommandCount, Is.EqualTo(1),
                $"{context}のBRG callbackが実出力したdirect draw command数が1ではありません。");
            Assert.That(actual.DirectDrawCommandCount, Is.EqualTo(expected.DirectDrawCommandCount),
                $"{context}でBRG direct draw command数が変化しました。");
            Assert.That(actual.IsRadialActive, Is.EqualTo(expected.IsRadialActive),
                $"{context}でRadial active状態が変化しました。");
            Assert.That(actual.IsFailOpen, Is.EqualTo(expected.IsFailOpen),
                $"{context}でfail-open状態が変化しました。");
            Assert.That(actual.IsRevisionSynchronized, Is.EqualTo(expected.IsRevisionSynchronized),
                $"{context}でrevision同期状態が変化しました。");
            AssertCullingMetricsEqual(expected.Metrics, actual.Metrics, context);
        }

        /// <summary>
        /// 1つのCamera viewで確定したculling metricsの基本不変条件を検証します。
        /// </summary>
        private static void AssertCullingMetricsAreInternallyConsistent(
            SaturnMesoCullingMetrics metrics,
            string context)
        {
            Assert.That(metrics.CullingCandidateCount, Is.GreaterThanOrEqualTo(metrics.FrustumVisibleCount),
                $"{context}のculling候補数が錐台通過数を下回っています。");
            Assert.That(metrics.FrustumVisibleCount, Is.GreaterThanOrEqualTo(metrics.VisibleInstanceCount),
                $"{context}の錐台通過数が最終可視ID数を下回っています。");
            Assert.That(metrics.VisibleInstanceCount, Is.GreaterThan(0),
                $"{context}のBRG view diagnosticsに可視instance IDがありません。");
            Assert.That(metrics.OmniRejectedCount, Is.GreaterThanOrEqualTo(0),
                $"{context}のOmni除外数が負値です。");
            Assert.That(metrics.IndeterminateCount, Is.GreaterThanOrEqualTo(0),
                $"{context}の不確定判定数が負値です。");
            Assert.That(metrics.FailOpenCount, Is.GreaterThanOrEqualTo(0),
                $"{context}のfail-open数が負値です。");
        }

        /// <summary>
        /// A→B→A比較でview別culling metricsの各項目を照合します。
        /// </summary>
        private static void AssertCullingMetricsEqual(
            SaturnMesoCullingMetrics expected,
            SaturnMesoCullingMetrics actual,
            string context)
        {
            Assert.That(actual.CullingCandidateCount, Is.EqualTo(expected.CullingCandidateCount),
                $"{context}でculling候補数が変化しました。");
            Assert.That(actual.FrustumVisibleCount, Is.EqualTo(expected.FrustumVisibleCount),
                $"{context}で錐台通過数が変化しました。");
            Assert.That(actual.VisibleInstanceCount, Is.EqualTo(expected.VisibleInstanceCount),
                $"{context}で最終可視ID数が変化しました。");
            Assert.That(actual.OmniRejectedCount, Is.EqualTo(expected.OmniRejectedCount),
                $"{context}でOmni除外数が変化しました。");
            Assert.That(actual.IndeterminateCount, Is.EqualTo(expected.IndeterminateCount),
                $"{context}で不確定判定数が変化しました。");
            Assert.That(actual.FailOpenCount, Is.EqualTo(expected.FailOpenCount),
                $"{context}でfail-open数が変化しました。");
        }

        private static void AssertRenderTextureHasFiniteColorAndDepth(
            RenderTexture target,
            Color backgroundColor,
            string cameraName)
        {
            Assert.That(target, Is.Not.Null, $"{cameraName}のRenderTextureがありません。");
            Assert.That(target.IsCreated(), Is.True, $"{cameraName}のRenderTextureが作成されていません。");
            Assert.That(target.depth, Is.GreaterThanOrEqualTo(16),
                $"{cameraName}のRenderTextureにdepth attachmentがありません。");

            RenderTexture previousActive = RenderTexture.active;
            Texture2D readback = new Texture2D(target.width, target.height, TextureFormat.RGBAHalf, false, true);
            try
            {
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0.0f, 0.0f, target.width, target.height), 0, 0, false);
                readback.Apply(false, false);
                Color[] pixels = readback.GetPixels();
                int magentaPixelCount = 0;
                int nonBackgroundPixelCount = 0;
                for (int index = 0; index < pixels.Length; index++)
                {
                    Color color = pixels[index];
                    if (!float.IsFinite(color.r) || !float.IsFinite(color.g) || !float.IsFinite(color.b) || !float.IsFinite(color.a))
                    {
                        Assert.Fail($"{cameraName}のRenderTextureに非有限colorが含まれます。pixel={index}");
                    }

                    if (color.r >= 0.98f && color.g <= 0.02f && color.b >= 0.98f)
                    {
                        magentaPixelCount++;
                    }

                    float redDelta = color.r - backgroundColor.r;
                    float greenDelta = color.g - backgroundColor.g;
                    float blueDelta = color.b - backgroundColor.b;
                    if ((redDelta * redDelta) + (greenDelta * greenDelta) + (blueDelta * blueDelta) > 0.0009f)
                    {
                        nonBackgroundPixelCount++;
                    }
                }

                Assert.That(magentaPixelCount, Is.EqualTo(0),
                    $"{cameraName}のRenderTextureにShader errorを示すマゼンタpixelがあります。");
                Assert.That(nonBackgroundPixelCount, Is.GreaterThan(0),
                    $"{cameraName}のRenderTextureにSaturn Sceneの描画結果がありません。");
            }
            finally
            {
                RenderTexture.active = previousActive;
                UnityEngine.Object.Destroy(readback);
            }
        }

        private static void ReleaseTarget(RenderTexture target)
        {
            if (target == null)
            {
                return;
            }

            if (target.IsCreated())
            {
                target.Release();
            }

            UnityEngine.Object.Destroy(target);
        }
    }
}
