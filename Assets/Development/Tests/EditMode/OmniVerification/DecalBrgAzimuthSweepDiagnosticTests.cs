using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;
using Omni.Editor.Overlay;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using OmniCullingDebug = Omni.Logical.OmniCullingDebug;

namespace Omni.Verification.Tests
{
    /// <summary>Functions/Decal の床色欠落が水平方位に依存するか、12方位と0度の反復で診断します。</summary>
    public sealed class DecalBrgAzimuthSweepDiagnosticTests
    {
        [Test]
        public void HorizontalRing_12AzimuthsWithZeroAnchors() =>
            new DecalVerificationSceneTests().DiagnoseBrgAzimuthSweep();
    }

    public sealed partial class DecalVerificationSceneTests
    {
        private static readonly int[] AzimuthSamples =
        {
            0, 30, 60, 90, 120, 150, 0, 180, 210, 240, 270, 300, 330, 0
        };

        private static readonly string[] AzimuthMarkerNames =
        {
            "Decal Footprint Left", "Decal Footprint Right",
            "Decal Footprint Near", "Decal Footprint Far"
        };

        [Serializable]
        private sealed class AzimuthImage
        {
            public BrgImageSignal wholeImage;
            public int centerIdPixels, centerIdDepthPixels, centerRedPixels, centerGreenPixels;
            public int centerNonNeutralNormalPixels;
            public bool legacyFloorVisible, brgFloorVisible;
        }

        [Serializable]
        private sealed class AzimuthArm
        {
            public string label, backend, preparation, cameraEntityId;
            public string cameraLogicalPosition, cameraLogicalRotation, receiverLogicalPosition;
            public bool firstRequestedDraw, cameraEnabled, projectorEnabled;
            public bool receiverSuppressed, fixtureGeometryPreservedAtZero;
            public int cameraBeginsBeforeCapture, cameraBeginsDuringCapture;
            public int backendGenerationBeforeCapture, backendGenerationAfterCapture;
            public int activeReceiverCount, markerCount;
            public Vector3 cameraProxyPosition, receiverProxyPosition;
            public Quaternion cameraProxyRotation;
            public BrgRebuildState brgBefore, brgAfter;
            public AzimuthImage image;
        }

        [Serializable]
        private sealed class AzimuthStation
        {
            public int azimuthDegrees;
            public string label, classification;
            public bool geometryMatched, legacyValid;
            public AzimuthArm brg, legacy;
        }

        [Serializable]
        private sealed class AzimuthReport
        {
            public string scope = "Diagnostic only: 12 finite horizontal azimuth samples at 30-degree intervals, " +
                "with 0-degree first/middle/last anchors. This is not continuous all-directions coverage " +
                "or a product acceptance. Each BRG/Legacy arm reloads the saved Functions/Decal scene. " +
                "The independent receiver ID draw follows, never precedes, the first main HDR/Depth/Normal draw.";
            public string scenePath = DecalVerificationSceneBuilder.ScenePath;
            public string classification = "not-captured", error;
            public int qualityBefore, qualityAfter, validLegacyStations, brgVisibleStations;
            public int brgMissingStations, brgPartialStations;
            public bool initialZeroDisappearanceReproduced, zeroAnchorLifecycleDrift;
            public bool allArmsCaptured, sceneSetupRestored, backendRestored, warpRestored;
            public bool cullingRestored, cullingSessionRestored, selectionRestored;
            public bool qualityRestored, pipelineRestored, asyncCompilationRestored;
            public bool sourceAssetsUnchanged, loadedScenesClean;
            public string[] sourceAssetPaths, sourceAssetHashesBefore, sourceAssetHashesAfter;
            public string[] sourceGuidsBefore, sourceGuidsAfter;
            public List<AzimuthStation> stations = new();
        }

        /// <summary>実床をCameraの周囲へ30度刻みで配置し、BRG初回色とLegacy陽性対照を比較します。</summary>
        internal void DiagnoseBrgAzimuthSweep()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False,
                    "未保存Sceneを閉じて方位診断しません。");
            Assert.That(OmniCullingDebug.UseCulling, Is.True,
                "カリングONを初回基準とします。現在のOFF値は変更しません。");
            Assert.That(SessionState.GetBool("Omni.Debug.UseCulling", true), Is.True,
                "OverlayのカリングSession値もONでなければ比較しません。");

            SceneSetup[] originalSetup = EditorSceneManager.GetSceneManagerSetup();
            bool savedSetup = originalSetup.Any(item => item.isLoaded && item.isActive &&
                !string.IsNullOrEmpty(item.path));
            NewSceneSetup bootstrap = NewSceneSetup.EmptyScene;
            if (!savedSetup)
            {
                Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
                Scene initial = SceneManager.GetSceneAt(0);
                Assert.That(initial.path, Is.Empty);
                Assert.That(initial.rootCount == 0 || IsFactorTestBootstrap(initial), Is.True,
                    "未知の未保存Sceneを閉じません。");
                Assert.That(Selection.objects, Is.Empty,
                    "未保存Scene内のSelectionを安定したIDで復元できません。");
                if (initial.rootCount != 0) bootstrap = NewSceneSetup.DefaultGameObjects;
            }

            string[] selectedIds = Selection.objects.Select(item =>
                GlobalObjectId.GetGlobalObjectIdSlow(item).ToString()).ToArray();
            string activeSelectionId = Selection.activeObject != null
                ? GlobalObjectId.GetGlobalObjectIdSlow(Selection.activeObject).ToString() : null;
            RadialSceneBatchBackendMode originalBackend = RadialBatchRendererRegistry.Mode;
            bool originalWarp = RadialGlobalRenderSystem.WarpEnabled;
            bool originalCulling = OmniCullingDebug.UseCulling;
            bool originalSessionCulling = SessionState.GetBool("Omni.Debug.UseCulling", true);
            bool originalAsyncCompilation = ShaderUtil.allowAsyncCompilation;
            bool previousStandardRequest = useStandardCameraRenderRequest;
            bool previousPngOnly = surfaceInputsPngOnly;
            int originalQuality = QualitySettings.GetQualityLevel();
            RenderPipelineAsset originalQualityPipeline = QualitySettings.renderPipeline;
            RenderPipelineAsset originalDefaultPipeline = GraphicsSettings.defaultRenderPipeline;

            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalBrgAzimuthSweep",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")));
            Directory.CreateDirectory(directory);
            var report = new AzimuthReport { qualityBefore = originalQuality };
            report.sourceAssetPaths = new[]
            {
                DecalVerificationSceneBuilder.ScenePath,
                DecalVerificationSceneBuilder.SurfaceCheckerMaterialPath,
                DecalVerificationSceneBuilder.CheckerMaterialPath,
                "Assets/Omni/Verification/Generated/Rendering/RenderingRegression_ForwardRenderer.asset"
            };
            foreach (string path in report.sourceAssetPaths)
            {
                Assert.That(File.Exists(path), Is.True, "診断に必要なassetがありません: " + path);
                Assert.That(File.Exists(path + ".meta"), Is.True, "GUIDを確認できません: " + path);
            }
            report.sourceAssetHashesBefore = report.sourceAssetPaths.Select(HashAzimuthAsset).ToArray();
            report.sourceGuidsBefore = report.sourceAssetPaths.Select(AssetDatabase.AssetPathToGUID).ToArray();

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                useStandardCameraRenderRequest = false;
                surfaceInputsPngOnly = true;
                for (int index = 0; index < AzimuthSamples.Length; index++)
                {
                    int azimuth = AzimuthSamples[index];
                    string label = index == 0 ? "zero-initial" : index == 6 ? "zero-middle" :
                        index == AzimuthSamples.Length - 1 ? "zero-final" : "azimuth-" + azimuth;
                    var station = new AzimuthStation { azimuthDegrees = azimuth, label = label };
                    report.stations.Add(station);
                    station.brg = CaptureAzimuthArm(azimuth, label, true, directory);
                    station.legacy = CaptureAzimuthArm(azimuth, label, false, directory);
                    station.geometryMatched = Vector3.Distance(station.brg.cameraProxyPosition,
                        station.legacy.cameraProxyPosition) < 0.0001f &&
                        Vector3.Distance(station.brg.receiverProxyPosition,
                            station.legacy.receiverProxyPosition) < 0.0001f &&
                        UnityEngine.Quaternion.Angle(station.brg.cameraProxyRotation,
                            station.legacy.cameraProxyRotation) < 0.01f &&
                        station.brg.cameraLogicalPosition == station.legacy.cameraLogicalPosition &&
                        station.brg.cameraLogicalRotation == station.legacy.cameraLogicalRotation &&
                        station.brg.receiverLogicalPosition == station.legacy.receiverLogicalPosition;
                    station.legacyValid = station.geometryMatched && station.legacy.firstRequestedDraw &&
                        station.legacy.image.legacyFloorVisible;
                    station.classification = !station.geometryMatched ? "invalid-fixture-geometry-mismatch" :
                        !station.legacyValid ? "invalid-fixture-legacy-floor-not-visible" :
                        !station.brg.firstRequestedDraw ? "invalid-brg-predraw" :
                        station.brg.image.brgFloorVisible ? "brg-floor-visible" :
                        station.brg.image.centerRedPixels == 0 &&
                        station.brg.image.centerGreenPixels == 0 ? "brg-floor-color-missing" :
                        "brg-floor-partial-or-depth-missing";
                }

                report.allArmsCaptured = report.stations.Count == AzimuthSamples.Length &&
                    report.stations.All(station => station.brg?.image != null && station.legacy?.image != null);
                report.validLegacyStations = report.stations.Count(station => station.legacyValid);
                report.brgVisibleStations = report.stations.Count(station => station.classification == "brg-floor-visible");
                report.brgMissingStations = report.stations.Count(station => station.classification == "brg-floor-color-missing");
                report.brgPartialStations = report.stations.Count(station =>
                    station.classification == "brg-floor-partial-or-depth-missing");
                report.initialZeroDisappearanceReproduced = report.stations[0].legacyValid &&
                    report.stations[0].brg.image.wholeImage.red == 0 &&
                    report.stations[0].brg.image.wholeImage.green == 0;
                string firstZero = report.stations[0].classification;
                report.zeroAnchorLifecycleDrift = report.stations[6].classification != firstZero ||
                    report.stations[AzimuthSamples.Length - 1].classification != firstZero;
                report.classification = report.validLegacyStations != AzimuthSamples.Length
                    ? "invalid-fixture-some-legacy-controls-failed"
                    : !report.initialZeroDisappearanceReproduced
                        ? "initial-zero-failure-not-reproduced; azimuth-causality-undetermined"
                        : report.zeroAnchorLifecycleDrift
                            ? "zero-anchor-lifecycle-drift; azimuth-causality-undetermined"
                            : report.brgVisibleStations > 0
                                ? "some-sampled-directions-visible; azimuth-dependent-candidate"
                                : report.brgPartialStations > 0
                                    ? "some-sampled-directions-partial; mechanism-unresolved"
                                    : "no-sampled-direction-recovered-main-color";
            }
            catch (Exception exception)
            {
                report.error = exception.ToString();
                throw;
            }
            finally
            {
                useStandardCameraRenderRequest = previousStandardRequest;
                surfaceInputsPngOnly = previousPngOnly;
                ShaderUtil.allowAsyncCompilation = originalAsyncCompilation;
                report.asyncCompilationRestored = ShaderUtil.allowAsyncCompilation == originalAsyncCompilation;
                RadialGlobalRenderSystem.WarpEnabled = originalWarp;
                report.warpRestored = RadialGlobalRenderSystem.WarpEnabled == originalWarp;
                try
                {
                    if (savedSetup) EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
                    else EditorSceneManager.NewScene(bootstrap, NewSceneMode.Single);
                }
                finally
                {
                    RadialSceneBatchRendererService.SetMode(originalBackend);
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                    RestoreAzimuthSelection(selectedIds, activeSelectionId);
                    report.sceneSetupRestored = savedSetup
                        ? SameSceneSetup(originalSetup, EditorSceneManager.GetSceneManagerSetup())
                        : SceneManager.sceneCount == 1 && !SceneManager.GetSceneAt(0).isDirty &&
                          (bootstrap == NewSceneSetup.EmptyScene
                              ? SceneManager.GetSceneAt(0).rootCount == 0
                              : IsFactorTestBootstrap(SceneManager.GetSceneAt(0)));
                    report.loadedScenesClean = Enumerable.Range(0, SceneManager.sceneCount)
                        .All(index => !SceneManager.GetSceneAt(index).isDirty);
                    report.backendRestored = RadialBatchRendererRegistry.Mode == originalBackend;
                    report.cullingRestored = OmniCullingDebug.UseCulling == originalCulling;
                    report.cullingSessionRestored = SessionState.GetBool("Omni.Debug.UseCulling", true) ==
                        originalSessionCulling;
                    report.selectionRestored = SameAzimuthSelection(selectedIds, activeSelectionId);
                    report.qualityAfter = QualitySettings.GetQualityLevel();
                    report.qualityRestored = report.qualityAfter == originalQuality;
                    report.pipelineRestored = QualitySettings.renderPipeline == originalQualityPipeline &&
                        GraphicsSettings.defaultRenderPipeline == originalDefaultPipeline;
                    report.sourceAssetHashesAfter = report.sourceAssetPaths.Select(HashAzimuthAsset).ToArray();
                    report.sourceGuidsAfter = report.sourceAssetPaths.Select(AssetDatabase.AssetPathToGUID).ToArray();
                    report.sourceAssetsUnchanged = report.sourceAssetHashesBefore.SequenceEqual(
                        report.sourceAssetHashesAfter) && report.sourceGuidsBefore.SequenceEqual(
                        report.sourceGuidsAfter);
                    File.WriteAllText(Path.Combine(directory, "azimuth-sweep.json"),
                        JsonUtility.ToJson(report, true));
                    TestContext.WriteLine(directory + " / " + report.classification);
                }
            }

            Assert.That(report.allArmsCaptured && report.validLegacyStations == AzimuthSamples.Length,
                Is.True, "方位fixtureのLegacy陽性対照または全撮影が成立しません: " + directory);
            Assert.That(report.sceneSetupRestored && report.loadedScenesClean &&
                report.backendRestored && report.warpRestored && report.cullingRestored &&
                report.cullingSessionRestored && report.selectionRestored && report.qualityRestored &&
                report.pipelineRestored && report.asyncCompilationRestored && report.sourceAssetsUnchanged,
                Is.True, "診断後のScene・Editor・asset状態を復元できません: " + directory);
        }

        private AzimuthArm CaptureAzimuthArm(int azimuth, string label, bool brg, string directory)
        {
            RadialSceneBatchRendererService.SetMode(brg
                ? RadialSceneBatchBackendMode.BatchRendererGroup : RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            RadialGlobalRenderSystem.WarpEnabled = true;
            Scene scene = EditorSceneManager.OpenScene(DecalVerificationSceneBuilder.ScenePath,
                OpenSceneMode.Single);
            // 保存済みSceneは元のMaterialです。Radial版の写しへ差し替えて測ります（Sceneは保存しません）。
            DecalVerificationSceneBuilder.UseRadialCopies(scene);
            string preparation = brg && azimuth == 0
                ? RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation() : "legacy";
            Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
            Renderer receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
            DecalProjector projector = Find<DecalProjector>(scene,
                DecalVerificationSceneBuilder.ProjectorName);
            Assert.That(scene.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<Renderer>(true)).Count(item => item.name ==
                DecalVerificationSceneBuilder.ReceiverName), Is.EqualTo(1));
            // 非0度はBRG登録前にLogical rawを変え、登録済みresidentの旧位置を使わない。
            // 0度は保存Sceneの姿勢にも登録順にも手を加えない。
            if (azimuth != 0)
            {
                PositionAzimuthFixture(scene, camera, receiver, azimuth);
                if (brg) preparation = RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            }
            projector.enabled = false;
            Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera,
                RenderingRegressionRenderingMode.Forward, out string reason), Is.True, reason);
            camera.enabled = brg;
            RadialCamera radial = camera.GetComponent<RadialCamera>();
            radial.mode = RadialMode.SmoothLinearLog;
            radial.autoRadialScale = false;
            radial.octaveStep = 1f;

            var arm = new AzimuthArm
            {
                label = label + (brg ? "-brg" : "-legacy"),
                backend = brg ? "BRG" : "Legacy",
                preparation = preparation,
                cameraEntityId = EntityId.ToULong(camera.GetEntityId()).ToString(),
                cameraEnabled = camera.enabled,
                projectorEnabled = projector.enabled,
                receiverSuppressed = receiver.forceRenderingOff,
                activeReceiverCount = scene.GetRootGameObjects().SelectMany(root =>
                    root.GetComponentsInChildren<Renderer>()).Count(item => item.name ==
                    DecalVerificationSceneBuilder.ReceiverName),
                markerCount = AzimuthMarkerNames.Count(name => Find<Renderer>(scene, name) != null),
                cameraProxyPosition = camera.transform.localPosition,
                cameraProxyRotation = camera.transform.localRotation,
                receiverProxyPosition = receiver.transform.localPosition,
                cameraLogicalPosition = camera.GetComponent<Omni.Logical.Transform>().LocalPosition.ToString(),
                cameraLogicalRotation = camera.GetComponent<Omni.Logical.Transform>().LocalRotation.ToString(),
                receiverLogicalPosition = receiver.GetComponent<Omni.Logical.Transform>().LocalPosition.ToString(),
                backendGenerationBeforeCapture = RadialSceneBatchRendererService.BackendGeneration
            };
            arm.fixtureGeometryPreservedAtZero = azimuth != 0 ||
                camera.transform.localPosition == new Vector3(0f, 8f, -9f) &&
                receiver.transform.localPosition == Vector3.zero && arm.markerCount == 4;
            Assert.That(arm.activeReceiverCount, Is.EqualTo(1));
            Assert.That(arm.markerCount, Is.EqualTo(4));
            Assert.That(arm.fixtureGeometryPreservedAtZero, Is.True,
                "0度では保存済みCamera/床/markerを変えません。");
            Assert.That(brg ? arm.receiverSuppressed : !arm.receiverSuppressed, Is.True,
                "床のBRG所有状態が期待と異なります。");
            if (brg)
            {
                arm.brgBefore = ReadBrgRebuildState(camera, receiver, "before-first-main", false);
                Assert.That(arm.brgBefore.active && arm.brgBefore.residentCount == 1, Is.True,
                    "0度基準と同じ単一床residentが必要です。");
            }

            int cameraBegins = 0;
            void OnBegin(ScriptableRenderContext _, Camera rendered)
            {
                if (rendered == camera) cameraBegins++;
            }
            RenderPipelineManager.beginCameraRendering += OnBegin;
            try
            {
                arm.cameraBeginsBeforeCapture = cameraBegins;
                arm.firstRequestedDraw = cameraBegins == 0;
                // 同じCapture内で主HDR/Depth/Normalを先に取り、独立IDはその後に描く。
                using var capture = CaptureWithShaderDiagnostics(camera, receiver, directory,
                    arm.label, captureRendererMask: true);
                Assert.That(capture.Width, Is.EqualTo(960));
                Assert.That(capture.Height, Is.EqualTo(540));
                arm.image = MeasureAzimuthImage(capture);
                arm.cameraBeginsDuringCapture = cameraBegins - arm.cameraBeginsBeforeCapture;
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= OnBegin;
            }

            arm.backendGenerationAfterCapture = RadialSceneBatchRendererService.BackendGeneration;
            if (brg)
            {
                arm.brgAfter = ReadBrgRebuildState(camera, receiver, "after-main-and-id", false);
                Assert.That(arm.brgAfter.active && arm.brgAfter.receiverSuppressed, Is.True);
            }
            return arm;
        }

        private static void PositionAzimuthFixture(Scene scene, Camera camera, Renderer receiver,
            int azimuthDegrees)
        {
            Assert.That(azimuthDegrees > 0 && azimuthDegrees < 360, Is.True);
            Vector3 eye = new Vector3(0f, 8f, -9f);
            Assert.That(camera.transform.localPosition, Is.EqualTo(eye));
            Assert.That(receiver.transform.localPosition, Is.EqualTo(Vector3.zero));
            float radians = azimuthDegrees * Mathf.Deg2Rad;
            Vector3 offset = new Vector3(9f * Mathf.Sin(radians), 0f,
                9f * Mathf.Cos(radians) - 9f);
            SetAzimuthLogicalPosition(receiver.GetComponent<Omni.Logical.Transform>(), offset);
            foreach (string name in AzimuthMarkerNames)
            {
                Renderer marker = Find<Renderer>(scene, name);
                Assert.That(marker, Is.Not.Null, name);
                Vector3 original = marker.transform.localPosition;
                SetAzimuthLogicalPosition(marker.GetComponent<Omni.Logical.Transform>(), original + offset);
            }
            UnityEngine.Quaternion targetRotation = UnityEngine.Quaternion.LookRotation(offset - eye,
                Vector3.up);
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(targetRotation.x, targetRotation.y,
                targetRotation.z, targetRotation.w, out var logicalRotation), Is.True);
            Omni.Logical.Transform cameraLogical = camera.GetComponent<Omni.Logical.Transform>();
            cameraLogical.LocalRotation = logicalRotation;
            cameraLogical.SyncUnityTransform();
            Assert.That(UnityEngine.Quaternion.Angle(camera.transform.localRotation, targetRotation),
                Is.LessThan(0.01f));
        }

        private static void SetAzimuthLogicalPosition(Omni.Logical.Transform logical, Vector3 localPosition)
        {
            Assert.That(logical, Is.Not.Null);
            Assert.That(Omni.Logical.Vector3.TryFromFloat3(localPosition, out var raw), Is.True);
            logical.LocalPosition = raw;
            logical.SyncUnityTransform();
            Assert.That(Vector3.Distance(logical.transform.localPosition, localPosition),
                Is.LessThan(0.0001f));
        }

        private static AzimuthImage MeasureAzimuthImage(LightingVerificationCaptureService.Capture capture)
        {
            Assert.That(capture.Mask.Length, Is.EqualTo(capture.Pixels.Length));
            Assert.That(capture.DepthPixels.Length, Is.EqualTo(capture.Pixels.Length));
            var result = new AzimuthImage { wholeImage = MeasureBrgImageSignal(capture) };
            float clearDepth = SystemInfo.usesReversedZBuffer ? 0f : 1f;
            for (int y = capture.Height / 4; y < capture.Height * 3 / 4; y++)
            for (int x = capture.Width / 4; x < capture.Width * 3 / 4; x++)
            {
                int index = y * capture.Width + x;
                if (!capture.Mask[index]) continue;
                result.centerIdPixels++;
                float rawDepth = capture.DepthPixels[index].g;
                if (!float.IsFinite(rawDepth) || Mathf.Abs(rawDepth - clearDepth) <= 1e-7f) continue;
                result.centerIdDepthPixels++;
                if (IsRed(capture.Pixels[index])) result.centerRedPixels++;
                if (IsGreen(capture.Pixels[index])) result.centerGreenPixels++;
                if (capture.NormalPixels.Length == capture.Pixels.Length)
                {
                    Color normal = capture.NormalPixels[index];
                    float deviation = Mathf.Max(Mathf.Abs(normal.r - .5f),
                        Mathf.Max(Mathf.Abs(normal.g - .5f), Mathf.Abs(normal.b - .5f)));
                    if (float.IsFinite(deviation) && deviation > 1e-5f)
                        result.centerNonNeutralNormalPixels++;
                }
            }
            result.legacyFloorVisible = result.centerIdPixels > 4096 &&
                result.centerIdDepthPixels > 4096 && result.centerRedPixels > 1024 &&
                result.centerGreenPixels > 1024;
            result.brgFloorVisible = result.legacyFloorVisible;
            return result;
        }

        private static string HashAzimuthAsset(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
        }

        private static void RestoreAzimuthSelection(string[] selectedIds, string activeId)
        {
            UnityEngine.Object Resolve(string value)
            {
                if (!GlobalObjectId.TryParse(value, out GlobalObjectId id)) return null;
                return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
            }
            UnityEngine.Object[] objects = selectedIds.Select(Resolve).ToArray();
            if (objects.Any(item => item == null)) return;
            Selection.objects = objects;
            if (activeId != null)
            {
                UnityEngine.Object active = Resolve(activeId);
                if (active != null) Selection.activeObject = active;
            }
        }

        private static bool SameAzimuthSelection(string[] selectedIds, string activeId)
        {
            string[] now = Selection.objects.Select(item =>
                GlobalObjectId.GetGlobalObjectIdSlow(item).ToString()).ToArray();
            string activeNow = Selection.activeObject != null
                ? GlobalObjectId.GetGlobalObjectIdSlow(Selection.activeObject).ToString() : null;
            return selectedIds.SequenceEqual(now) && activeId == activeNow;
        }
    }
}
