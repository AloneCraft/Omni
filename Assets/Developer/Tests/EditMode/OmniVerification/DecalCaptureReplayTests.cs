using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Verification.Editor;
using Omni.Verification.Editor.AxisTests;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Omni.Verification.Tests
{
    /// <summary>保存済み画像と実際の Game View で、最初の欠落の判定と証跡を検証します。</summary>
    public sealed class DecalCaptureReplayTests
    {
        private const string DecalScene = "Assets/Developer/Verification/Core/Examples/Decal_CheckerFootprint.unity";
        private const string CameraScene = "Assets/Developer/Verification/Core/SharedScenes/3Cameras.unity";
        private const string FirstFailureReport = "game-view-decal-first-failure.json";

        [TestCase("game-view-unmatched.png", 0, false)]
        [TestCase("game-view.png", 142817, true)]
        public void SavedGameViewDeterminesCaptureResult(string gameViewImage, int standardBlue, bool expectedPassed)
        {
            Color32[] gameView = ReadPng(gameViewImage, out int width);
            int[] blue = DistanceComparisonSceneBuilder.MeasureGameViewDecal(gameView, width);
            Assert.That(blue, Is.EqualTo(new[] { standardBlue, 143373, 143317 }));
            bool visible = DistanceComparisonSceneBuilder.AllGameViewColumnsVisible(blue);
            Assert.That(visible, Is.EqualTo(expectedPassed));
            AssertCaptureResult(visible, expectedPassed);
        }

        [Test]
        public void SavedGameViewRecoveryKeepsTheFirstMissingColumn()
        {
            Color32[] missing = ReadPng("game-view-unmatched.png", out int missingWidth);
            Color32[] recovered = ReadPng("game-view.png", out int recoveredWidth);
            var observation = new DecalGameViewObservation();
            Assert.That(observation.TryObserve(null, 0, bindingsMatch: true), Is.False);
            Assert.That(observation.Passed, Is.Null);
            Assert.That(observation.TryObserve(missing, missingWidth, bindingsMatch: true), Is.True);
            Assert.That(observation.TryObserve(recovered, recoveredWidth, bindingsMatch: true), Is.False);
            Assert.That(observation.ProjectionBlue, Is.EqualTo(new[] { 0, 143373, 143317 }));
            Assert.That(observation.Passed, Is.False);
            AssertCaptureResult(observation.Passed.Value, expectedPassed: false);

            var control = new DecalGameViewObservation();
            Assert.That(control.TryObserve(recovered, recoveredWidth, bindingsMatch: true), Is.True);
            Assert.That(control.ProjectionBlue, Is.EqualTo(new[] { 142817, 143373, 143317 }));
            Assert.That(control.Passed, Is.True);
        }

        [Test]
        public void ProjectionWithoutFloorInOneColumnFails()
        {
            var pixels = new Color32[3 * 2200];
            var projection = new Color32(10, 30, 220, 255);
            var floor = new Color32(10, 220, 30, 255);
            var black = new Color32(0, 0, 0, 255);
            for (int index = 0; index < pixels.Length; index++)
            {
                pixels[index] = index / 3 < 1100 ? projection : index % 3 == 0 ? black : floor;
            }
            var observation = new DecalGameViewObservation();
            Assert.That(observation.TryObserve(pixels, 3, bindingsMatch: true), Is.True);
            Assert.That(observation.ProjectionBlue, Is.EqualTo(new[] { 1100, 1100, 1100 }));
            Assert.That(observation.FloorGreen, Is.EqualTo(new[] { 0, 1100, 1100 }));
            Assert.That(observation.Passed, Is.False);
        }

        [UnityTest]
        public IEnumerator LiveMissingStandardImageKeepsFirstFrameEvidenceAndRecovers()
        {
            Scene activeBefore = SceneManager.GetActiveScene();
            string[] autoOpened = SessionState.GetString("Omni.Comparison.AutoOpenedScenes", string.Empty).Split('\n');
            var existingScenes = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.isLoaded && (scene.isDirty || !autoOpened.Contains(scene.path)))
                .Select(scene => (Scene: scene, Dirty: scene.isDirty)).ToArray();
            Scene sample = SceneManager.GetSceneByPath(DecalScene);
            bool openedSample = !sample.isLoaded;
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalGameViewEvidence",
                $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}"));
            string failedDirectory = Path.Combine(directory, "injected");
            string immediateDirectory = Path.Combine(directory, "immediate");
            string recoveredDirectory = Path.Combine(directory, "restored");
            Texture2D black = null;
            Directory.CreateDirectory(failedDirectory);
            Directory.CreateDirectory(recoveredDirectory);
            TestContext.WriteLine(directory);
            try
            {
                if (openedSample)
                {
                    sample = EditorSceneManager.OpenScene(DecalScene, OpenSceneMode.Additive);
                }
                Assert.That(SceneManager.SetActiveScene(sample), Is.True);

                DistanceComparisonPresentation presentation = null;
                DistanceComparisonPresentation.DisplaySnapshot snapshot = default;
                bool ready = false;
                for (int frame = 0; frame < 90 && !ready; frame++)
                {
                    presentation = OmniComparisonSceneLoader.GetPresentation(sample);
                    ready = presentation != null && presentation.TryGetDisplaySnapshot(out snapshot) &&
                        snapshot.Standard.MatchesBinding && snapshot.Logarithmic.MatchesBinding &&
                        snapshot.Reference.MatchesBinding && presentation.ReferenceView.LastImage != null &&
                        HasProjection(snapshot.Standard.CameraTarget) && HasProjection(snapshot.Logarithmic.CameraTarget) &&
                        HasProjection(snapshot.Reference.CameraTarget);
                    if (!ready)
                    {
                        EditorApplication.QueuePlayerLoopUpdate();
                        yield return null;
                    }
                }
                Assert.That(ready, Is.True, "故障注入前の通常描画で3列すべてに投影が必要です。 " + directory);
                Assert.That(presentation.gameObject.scene.path, Is.EqualTo(CameraScene));

                var image = snapshot.Standard.Image;
                Texture original = image.image;
                black = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                black.SetPixels32(Enumerable.Repeat(new Color32(0, 0, 0, 255), 4).ToArray());
                black.Apply();
                string reportPath = Path.Combine(failedDirectory, FirstFailureReport);
                bool? injectedPassed = null;
                int renderCount = 0;
                void RecordRender(ScriptableRenderContext context, Camera camera)
                {
                    if (camera == snapshot.Standard.Camera || camera == snapshot.Logarithmic.Camera ||
                        camera == snapshot.Reference.Camera || camera == snapshot.OutputCamera)
                    {
                        renderCount++;
                    }
                }
                RenderPipelineManager.beginCameraRendering += RecordRender;
                try
                {
                    image.image = black;
                    // 証跡が現れたステップを同期的に観測し、同じステップ内で再描画していないことも確認します。
                    IEnumerator capture = DistanceComparisonSceneBuilder.CaptureDecalGameView(
                        failedDirectory, presentation, passed => injectedPassed = passed);
                    try
                    {
                        bool more;
                        do
                        {
                            int before = renderCount;
                            more = capture.MoveNext();
                            if (File.Exists(reportPath))
                            {
                                Assert.That(more, Is.False, "最初の失敗を保存した後の次の描画更新を要求しません。");
                                Assert.That(renderCount, Is.EqualTo(before), "失敗の採点と保存の間に比較Cameraを再描画しません。");
                            }
                            if (more)
                            {
                                yield return capture.Current;
                            }
                        }
                        while (more);
                    }
                    finally
                    {
                        (capture as IDisposable)?.Dispose();
                    }

                    Assert.That(injectedPassed, Is.False, directory);
                    Assert.That(File.Exists(reportPath), Is.True, reportPath);
                    AssertLiveEvidence(reportPath, snapshot, black);
                }
                finally
                {
                    RenderPipelineManager.beginCameraRendering -= RecordRender;
                    image.image = original;
                }

                byte[] savedFirstFailure = File.ReadAllBytes(reportPath);
                bool? immediatePassed = null;
                yield return DistanceComparisonSceneBuilder.CaptureDecalGameView(
                    immediateDirectory, presentation, passed => immediatePassed = passed);
                TestContext.WriteLine($"Image 復元の直後 passed={immediatePassed} {immediateDirectory}");

                // 意図的な次の試行はシーンの通常ライフサイクルを通し、別の公開世代を観測します。
                // 手動で開いたサンプルは、共通カメラの Scene を経由して接続を更新します。
                Scene cameras = SceneManager.GetSceneByPath(CameraScene);
                Assert.That(SceneManager.SetActiveScene(cameras), Is.True);
                for (int frame = 0; frame < 60 && OmniComparisonSceneLoader.GetPresentation(sample) != null; frame++)
                {
                    EditorApplication.QueuePlayerLoopUpdate();
                    yield return null;
                }
                Assert.That(OmniComparisonSceneLoader.GetPresentation(sample), Is.Null);
                if (openedSample)
                {
                    Assert.That(EditorSceneManager.CloseScene(sample, true), Is.True);
                    sample = EditorSceneManager.OpenScene(DecalScene, OpenSceneMode.Additive);
                }
                Assert.That(SceneManager.SetActiveScene(sample), Is.True);
                yield return WaitForRenderedComparison(sample, snapshot.Generation,
                    (current, display) =>
                    {
                        presentation = current;
                        Assert.That(display.Standard.Image, Is.Not.SameAs(snapshot.Standard.Image));
                        Assert.That(display.Logarithmic.Image, Is.Not.SameAs(snapshot.Logarithmic.Image));
                        Assert.That(display.Reference.Image, Is.Not.SameAs(snapshot.Reference.Image));
                        Assert.That(display.Sample.gameObject.scene, Is.EqualTo(sample));
                        TestContext.WriteLine($"再接続した世代 {snapshot.Generation} → {display.Generation}");
                    });

                bool? recoveredPassed = null;
                yield return DistanceComparisonSceneBuilder.CaptureDecalGameView(
                    recoveredDirectory, presentation, passed => recoveredPassed = passed);
                Assert.That(recoveredPassed, Is.True, recoveredDirectory);
                Assert.That(File.Exists(Path.Combine(recoveredDirectory, FirstFailureReport)), Is.False);
                Color32[] restored = ReadPngFile(Path.Combine(recoveredDirectory, "game-view.png"), out int restoredWidth);
                Assert.That(DistanceComparisonSceneBuilder.AllGameViewColumnsVisible(
                    DistanceComparisonSceneBuilder.MeasureGameViewDecal(restored, restoredWidth)), Is.True);
                Assert.That(File.ReadAllBytes(reportPath), Is.EqualTo(savedFirstFailure));
            }
            finally
            {
                try
                {
                    if (activeBefore.IsValid() && activeBefore.isLoaded && SceneManager.GetActiveScene() != activeBefore)
                    {
                        SceneManager.SetActiveScene(activeBefore);
                    }
                    if (openedSample && sample.IsValid() && sample.isLoaded)
                    {
                        EditorSceneManager.CloseScene(sample, true);
                    }
                }
                finally
                {
                    // 直前のパネル描画が使うテクスチャを新しい表示の観測まで保持します。
                    if (black != null)
                    {
                        Object.DestroyImmediate(black);
                    }
                }
            }

            foreach (var previous in existingScenes)
            {
                Assert.That(previous.Scene.IsValid() && previous.Scene.isLoaded, Is.True);
                Assert.That(previous.Scene.isDirty, Is.EqualTo(previous.Dirty), previous.Scene.path);
            }
        }

        private static IEnumerator WaitForRenderedComparison(Scene sample, long previousGeneration,
            Action<DistanceComparisonPresentation, DistanceComparisonPresentation.DisplaySnapshot> ready)
        {
            DistanceComparisonPresentation presentation = null;
            long renderedGeneration = 0;
            void ObserveOutput(ScriptableRenderContext context, Camera camera)
            {
                if (presentation != null && presentation.TryGetDisplaySnapshot(out var display) &&
                    display.OutputCamera == camera && display.Generation > previousGeneration &&
                    display.Standard.MatchesBinding && display.Logarithmic.MatchesBinding &&
                    display.Reference.MatchesBinding)
                {
                    renderedGeneration = display.Generation;
                }
            }
            Type gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            Assert.That(gameViewType, Is.Not.Null);
            RenderPipelineManager.endCameraRendering += ObserveOutput;
            try
            {
                for (int frame = 0; frame < 90; frame++)
                {
                    presentation = OmniComparisonSceneLoader.GetPresentation(sample);
                    if (presentation != null && presentation.TryGetDisplaySnapshot(out var current) &&
                        current.Generation > previousGeneration && current.Generation == renderedGeneration &&
                        current.Standard.MatchesBinding && current.Logarithmic.MatchesBinding &&
                        current.Reference.MatchesBinding && HasProjection(current.Standard.CameraTarget) &&
                        HasProjection(current.Logarithmic.CameraTarget) && HasProjection(current.Reference.CameraTarget))
                    {
                        ready(presentation, current);
                        yield break;
                    }
                    foreach (EditorWindow view in Resources.FindObjectsOfTypeAll(gameViewType).OfType<EditorWindow>())
                    {
                        view.Repaint();
                    }
                    EditorApplication.QueuePlayerLoopUpdate();
                    yield return null;
                }
                Assert.Fail("再接続した比較世代の出力カメラと3列の描画を観測できませんでした。");
            }
            finally
            {
                RenderPipelineManager.endCameraRendering -= ObserveOutput;
            }
        }

        private static void AssertLiveEvidence(string reportPath,
            DistanceComparisonPresentation.DisplaySnapshot snapshot, Texture black)
        {
            string directory = Path.GetDirectoryName(reportPath);
            var report = JsonUtility.FromJson<FailureReport>(File.ReadAllText(reportPath));
            Assert.That(report.outcome, Is.EqualTo("Failed"));
            Assert.That(report.sampleScene, Is.EqualTo(DecalScene));
            Assert.That(report.generation, Is.EqualTo(snapshot.Generation));
            Assert.That(report.panelVersion, Is.EqualTo(snapshot.PanelVersion));
            Assert.That(report.frame, Is.EqualTo(Time.frameCount));
            Assert.That(report.renderedFrame, Is.EqualTo(Time.renderedFrameCount));
            Assert.That(report.outputCameraId, Is.EqualTo(Id(snapshot.OutputCamera)));
            Assert.That(report.gameViewTextureId, Is.Not.Empty);
            Assert.That(report.gameViewFile, Is.EqualTo("game-view-unmatched.png"));
            Color32[] gameView = ReadPngFile(Path.Combine(directory, report.gameViewFile), out int width);
            int[] projection = DistanceComparisonSceneBuilder.MeasureGameViewDecal(gameView, width);
            (int[] floor, _) = DecalGameViewObservation.MeasureColumns(gameView, width);
            Assert.That(projection[0], Is.Zero, "置換した標準列で投影は見えません。");
            Assert.That(floor[0], Is.Zero);
            Assert.That(projection[1], Is.GreaterThan(1000));
            Assert.That(projection[2], Is.GreaterThan(1000));
            Assert.That(report.columns.Select(column => column.name), Is.EqualTo(new[] { "standard", "logarithmic", "cpu" }));
            var expected = new[] { snapshot.Standard, snapshot.Logarithmic, snapshot.Reference };
            for (int index = 0; index < expected.Length; index++)
            {
                ColumnReport column = report.columns[index];
                Assert.That(column.cameraId, Is.EqualTo(Id(expected[index].Camera)));
                Assert.That(column.imageAttached, Is.True);
                Assert.That(column.matchesBinding, Is.EqualTo(index != 0));
                Assert.That(column.gameViewProjectionBlue, Is.EqualTo(projection[index]));
                Assert.That(column.gameViewFloorGreen, Is.EqualTo(floor[index]));
                Assert.That(column.cameraTarget.textureId, Is.EqualTo(Id(expected[index].CameraTarget)));
                Assert.That(column.imageTarget.textureId, Is.EqualTo(Id(index == 0 ? black : expected[index].ImageTarget)));
                Assert.That(column.cameraTarget.projectionBlue, Is.GreaterThan(0));
                Assert.That(column.cameraTarget.file, Is.EqualTo($"game-view-{column.name}-target-before-redraw.png"));
                Color32[] target = ReadPngFile(Path.Combine(directory, column.cameraTarget.file), out int targetWidth);
                Assert.That(targetWidth, Is.EqualTo(expected[index].CameraTarget.width));
                var counts = DecalGameViewObservation.MeasureTexture(target);
                Assert.That(column.cameraTarget.floorGreen, Is.EqualTo(counts.Floor));
                Assert.That(column.cameraTarget.projectionBlue, Is.EqualTo(counts.Projection));
            }
            TargetReport replaced = report.columns[0].imageTarget;
            Assert.That(replaced.projectionBlue, Is.Zero);
            Assert.That(replaced.floorGreen, Is.Zero);
            Assert.That(replaced.file, Is.EqualTo("game-view-standard-image-before-redraw.png"));
            Color32[] image = ReadPngFile(Path.Combine(directory, replaced.file), out int imageWidth);
            Assert.That(imageWidth, Is.EqualTo(black.width));
            Assert.That(image.All(pixel => pixel.r == 0 && pixel.g == 0 && pixel.b == 0), Is.True);
        }

        private static bool HasProjection(RenderTexture target)
        {
            Color32[] pixels = ComparisonCapture.Read(target, out _);
            return DistanceComparisonSceneBuilder.MeasureGameViewDecal(pixels, target.width).Sum() > 0;
        }

        private static string Id(Object value) =>
            EntityId.ToULong(value.GetEntityId()).ToString(CultureInfo.InvariantCulture);

        [Serializable]
        private sealed class FailureReport
        {
            public string outcome = string.Empty;
            public string sampleScene = string.Empty;
            public long generation = -1;
            public int panelVersion = -1;
            public int frame = -1;
            public int renderedFrame = -1;
            public string outputCameraId = string.Empty;
            public string gameViewTextureId = string.Empty;
            public string gameViewFile = string.Empty;
            public ColumnReport[] columns = Array.Empty<ColumnReport>();
        }

        [Serializable]
        private sealed class ColumnReport
        {
            public string name = string.Empty;
            public string cameraId = string.Empty;
            public bool imageAttached = false;
            public bool matchesBinding = false;
            public int gameViewProjectionBlue = -1;
            public int gameViewFloorGreen = -1;
            public TargetReport cameraTarget = null;
            public TargetReport imageTarget = null;
        }

        [Serializable]
        private sealed class TargetReport
        {
            public string textureId = string.Empty;
            public string file = string.Empty;
            public int floorGreen = -1;
            public int projectionBlue = -1;
        }

        private static void AssertCaptureResult(bool visible, bool expectedPassed)
        {
            // 通常表示だけが異なり、撮影用の別撮り画像3枚は両方で完全に同じでした。
            Color32[] standard = ReadPng("standard.png", out _);
            Color32[] logarithmic = ReadPng("logarithmic.png", out _);
            Color32[] cpu = ReadPng("cpu-reference.png", out _);
            string directory = Path.Combine("Temp", "DecalCaptureReplay-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                DistanceComparisonSceneBuilder.CheckExamplePixels(VerificationMigrationExampleBuilder.DecalOctave,
                    directory, GraphicsFormat.D24_UNorm_S8_UInt, standard, logarithmic, cpu, 126082, standard[0],
                    observedParticles: true, requireGpuImageParity: false, requireCpuImageParity: false,
                    decalGameViewPassed: visible);
                string[] result = File.ReadAllLines(Path.Combine(directory, "result.txt"));
                Assert.That(result, Does.Contain("blue-standard-logarithmic-cpu=34515,34638,34638"));
                Assert.That(result, Does.Contain("projection-passed=True"));
                Assert.That(result, Does.Contain($"game-view-decal-passed={expectedPassed}"));
                Assert.That(result, Does.Contain($"passed={expectedPassed}"));
            }
            finally
            {
                File.Delete(Path.Combine(directory, "result.txt"));
                File.Delete(Path.Combine(directory, "decal-reference.txt"));
                Directory.Delete(directory);
            }
        }

        private static Color32[] ReadPng(string fileName, out int width)
        {
            string path = Path.Combine(Application.dataPath, "..", "DevelopmentDocs", "VerificationArtifacts", "DecalCaptureReplay", fileName);
            return ReadPngFile(path, out width);
        }

        private static Color32[] ReadPngFile(string path, out int width)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(texture.LoadImage(File.ReadAllBytes(path)), Is.True, path);
                width = texture.width;
                return texture.GetPixels32();
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }
    }
}
