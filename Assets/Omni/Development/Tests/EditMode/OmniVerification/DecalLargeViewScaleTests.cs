using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Omni.TestSupport;
using static Omni.TestSupport.SceneViewTestSupport;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// View Scale M が大きいときも Decal Projector が描かれ続けることを実描画で検証します。
    /// Projector の立方体は物理距離のまま描かれ、depth buffer は写像後の距離 log2(1 + d·M) です。
    /// URP 固定の ZTest Greater は、写像後のシーンが立方体の背面より遠くなると全面で落ちるため、
    /// 既存の検証（M = 1 / 10 / 100）では見えない M の領域で Decal が消えていました。
    /// </summary>
    public sealed partial class DecalVerificationSceneTests
    {
        // 床の写像後距離 log2(1 + d·M) が立方体の背面（約 13.5 m）を超える領域を含めます。
        // near = 0.01 / M は Scalar の最小単位（2^-96）へ量子化されます。log2M が 75 を超えると
        // 量子化で log2M が 1e-4 を超えてずれ、AssertStepCurve が成り立たないため、70 までにします。
        private static readonly int[] LargeLog2ViewScales = { 10, 30, 60, 70 };

        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, false, false)]
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, true, false)]
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, false, true)]
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus, true, true)]
        public void Checker_RemainsDrawnWhenViewScaleIsLarge(
            RenderingRegressionRenderingMode mode, bool terminalOffset, bool brg)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False,
                    "Decal GPU test requires saved scenes before restoring the scene setup.");
            }
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + mode +
                (terminalOffset ? "-translated" : "-origin") + (brg ? "-brg" : "-legacy");
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalLargeViewScale", runId));
            Directory.CreateDirectory(directory);
            var measurements = new List<Comparison>();
            RadialLoadedScenesScope radialScope = null;
            try
            {
                RadialSceneBatchRendererService.SetMode(brg
                    ? RadialSceneBatchBackendMode.BatchRendererGroup
                    : RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(DecalVerificationSceneBuilder.ScenePath, OpenSceneMode.Single);
                // 保存済みSceneは標準状態です。HEADまでと同じRadial状態で測るため、このSceneだけを切り替えます。
                radialScope = RadialLoadedScenesScope.Enter(scene);
                if (brg)
                {
                    string preparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                        .PrepareLoadedSceneSidecarsForAutomation();
                    Assert.That(RadialSceneBatchRendererService.IsActive, Is.True,
                        preparation + "; " + RadialSceneBatchRendererService.LastFailureReason);
                }
                Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                Renderer receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                DecalProjector projector = Find<DecalProjector>(scene, DecalVerificationSceneBuilder.ProjectorName);
                if (terminalOffset)
                {
                    // Terminalのrootと同じ平行移動。相対配置を保ち、絶対座標中継の桁落ちだけを強めます。
                    foreach (GameObject root in scene.GetRootGameObjects())
                    {
                        Vector3 position = root.transform.position + new Vector3(74f, 364f, -2419f);
                        if (root.TryGetComponent(out Omni.Logical.Transform logical))
                        {
                            Assert.That(Omni.Logical.Vector3.TryFromFloat3(position, out var logicalPosition), Is.True);
                            logical.LocalPosition = logicalPosition;
                            logical.SyncUnityTransform();
                        }
                        else
                        {
                            root.transform.position = position;
                        }
                    }
                }
                Assert.That(projector.material, Is.Not.Null);
                Assert.That(projector.enabled, Is.True);
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                Assert.That(radial, Is.Not.Null);
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera, mode, out string reason), Is.True, reason);
                string technique = ObserveDecalTechnique(camera, mode, out string rendererDataPath, out int techniqueValue);
                camera.enabled = brg;
                if (brg)
                {
                    // Renderer選択とCamera有効化の後に、そのCameraを含むBRG世代を確定する。
                    RadialSceneBatchRendererService.RequestRebuild();
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                }
                if (!brg) radial.enabled = true;

                // 基準: M = 1。ここでDecalが描かれていなければ、以降の比較は意味を持ちません。
                radial.SetViewScale(1f);
                using var reference = CaptureWithShaderDiagnostics(camera, receiver, directory, "m-1");
                Assert.That(reference.HasRadialSnapshot && reference.RadialActive, Is.True,
                    "Radial capture must use a Radial camera packet.");
                AssertStepCurve(reference, 1f);
                projector.enabled = false;
                using var referenceFloor = CaptureWithShaderDiagnostics(camera, receiver, directory, "m-1-floor");
                projector.enabled = true;

                foreach (int log2 in LargeLog2ViewScales)
                {
                    float scale = Mathf.Pow(2f, log2);
                    float step = Mathf.Pow(2f, -log2);
                    radial.SetViewScale(scale);
                    using var large = CaptureWithShaderDiagnostics(camera, receiver, directory, "m-2p" + log2);
                    projector.enabled = false;
                    using var largeFloor = CaptureWithShaderDiagnostics(camera, receiver, directory, "m-2p" + log2 + "-floor");
                    projector.enabled = true;
                    Assert.That(large.HasRadialSnapshot && large.RadialActive, Is.True);
                    // SetViewScaleはnearをScalarへ変換できないと M = 1 へ戻るため、ここで検知します。
                    AssertStepCurve(large, step);
                    AssertStepCurve(largeFloor, step);
                    Assert.That(Vector3.Distance(large.CameraPosition, reference.CameraPosition), Is.LessThan(1e-4f),
                        "The camera must not move while the view scale changes.");
                    // 床だけの対照: 床が崩れたのか、Decalだけが消えたのかを分けます。
                    string floor = CompareSurface(referenceFloor, largeFloor);
                    float floorLuminanceRatio = MeanFloorLuminance(largeFloor) / MeanFloorLuminance(referenceFloor);
                    TestContext.WriteLine($"log2M={log2} floor: {floor}, floorLuminanceRatio={floorLuminanceRatio:R}");
                    Comparison decal = Compare(reference, large, "1-to-2^" + log2);
                    // 床だけの撮影でも、Mが大きいほど輝度が下がります（2^70で約4%）。これはDecalと無関係の照明側の
                    // 現象なので、色の絶対誤差（rgbErrorP95）は参考値にとどめ、「描かれ、同じ位置にある」ことと、
                    // 輝度の変化が床と同じことだけを合否にします。
                    decal.passed = decal.measuredPixels >= 4096 && decal.maskCoverageAreaRatio >= .99f &&
                        decal.cyanCandidate >= decal.cyanReference * .9f &&
                        decal.magentaCandidate >= decal.magentaReference * .9f &&
                        decal.changedColorFraction <= .005f &&
                        Mathf.Abs(decal.luminanceRatio - floorLuminanceRatio) <= .03f;
                    measurements.Add(decal);
                }

                var report = new LargeViewScaleReport
                {
                    runId = runId, renderer = mode.ToString(), technique = technique,
                    rendererDataPath = rendererDataPath, techniqueValue = techniqueValue,
                    terminalOffset = terminalOffset, brg = brg,
                    log2ViewScales = LargeLog2ViewScales, comparisons = measurements.ToArray()
                };
                string json = JsonUtility.ToJson(report, true);
                File.WriteAllText(Path.Combine(directory, "result.json"), json);
                TestContext.WriteLine(directory + "\n" + json);
                Assert.That(measurements.All(result => result.passed), Is.True,
                    "The decal disappeared or moved at a large view scale. Evidence: " + directory + "\n" + json);
            }
            finally
            {
                radialScope?.Dispose();
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                try
                {
                    // TestRunnerは最初のケースへ保存pathのない空Sceneを渡すことがあります。
                    if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                        EditorSceneManager.RestoreSceneManagerSetup(setup);
                    else
                        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
                finally
                {
                    RadialSceneBatchRendererService.SetMode(previousBackend);
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                }
            }
        }

        /// <summary>受け面の赤・緑の画素（Decalの外）の平均輝度です。Mによる照明側の変化を測る対照に使います。</summary>
        private static float MeanFloorLuminance(LightingVerificationCaptureService.Capture capture)
        {
            double sum = 0d;
            int count = 0;
            for (int y = 4; y < capture.Height - 4; y++)
            for (int x = 4; x < capture.Width - 4; x++)
            {
                if (!Interior(capture.Mask, capture.Width, x, y)) continue;
                Color pixel = capture.Pixels[y * capture.Width + x];
                if (!IsRed(pixel) && !IsGreen(pixel)) continue;
                sum += .2126 * pixel.r + .7152 * pixel.g + .0722 * pixel.b;
                count++;
            }
            Assert.That(count, Is.GreaterThan(4096), "The floor checker is not visibly sampled.");
            return (float)(sum / count);
        }

        [Serializable]
        private sealed class LargeViewScaleReport
        {
            public string runId;
            public string renderer;
            public string technique;
            public string rendererDataPath;
            public int techniqueValue;
            public bool terminalOffset;
            public bool brg;
            public int[] log2ViewScales;
            public Comparison[] comparisons;
        }
    }
}
