using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Verification.Editor.AxisTests;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Omni.Verification.Tests
{
    /// <summary>利用者向け比較のアセットを開く入口と、追加シーンの所有権を確認します。</summary>
    public sealed class OmniComparisonSceneLoadingTests
    {
        private const string Verification = "Assets/Developer/Verification/Core/";
        private const string Distance = Verification + "Examples/Distance_FarSurfaceSeparation.unity";
        private const string Cameras = Verification + "SharedScenes/3Cameras.unity";
        private const string Motion = Verification + "Examples/Axes_Motion.unity";
        private const string MotionPlayOwnsScene = "Omni.Verification.Tests.MotionScrubberOwnsScene";

        [UnityTest]
        public IEnumerator SceneSwitchAndPanelReloadBindThreeImagesToCurrentGeneration()
        {
            const string decal = Verification + "Examples/Decal_CheckerFootprint.unity";
            const string sixWay = Verification + "Examples/Lighting_SixWay.unity";
            Scene previous = SceneManager.GetActiveScene();
            var opened = new List<Scene>();
            PanelRenderer panel = null;
            VisualTreeAsset previousTree = null;
            VisualTreeAsset replacementTree = null;
            try
            {
                Scene first = OpenAdditive(decal);
                Assert.That(SceneManager.SetActiveScene(first), Is.True);
                yield return WaitForBinding(decal);
                var rig = Component<DistanceComparisonPresentation>(SceneManager.GetSceneByPath(Cameras));
                yield return WaitForDisplay(rig);
                var a = ReadDisplay(rig, decal);

                Scene other = OpenAdditive(sixWay);
                Assert.That(SceneManager.SetActiveScene(other), Is.True);
                yield return WaitForBinding(sixWay);
                yield return WaitForDisplay(rig);
                var b = ReadDisplay(rig, sixWay);
                Assert.That(b.Generation, Is.GreaterThan(a.Generation));
                Assert.That(b.Reference.Camera, Is.SameAs(a.Reference.Camera));
                AssertReleased(a);

                // 欠落の観測に使う API は、実 Image から参照が外れた状態も返します。
                b.Standard.Image.image = null;
                try
                {
                    Assert.That(rig.TryGetDisplaySnapshot(out var missing), Is.True);
                    Assert.That(missing.Generation, Is.EqualTo(b.Generation));
                    Assert.That(missing.Standard.CameraTarget, Is.SameAs(b.Standard.CameraTarget));
                    Assert.That(missing.Standard.Image, Is.SameAs(b.Standard.Image));
                    Assert.That(missing.Standard.ImageTarget, Is.Null);
                    Assert.That(missing.Standard.MatchesBinding, Is.False);
                }
                finally { b.Standard.Image.image = b.Standard.ImageTarget; }

                // VisualTreeAsset の交換で PanelRenderer 自身の UI 再生成経路を通します。
                panel = b.Panel;
                previousTree = panel.visualTreeAsset;
                replacementTree = ScriptableObject.CreateInstance<VisualTreeAsset>();
                replacementTree.hideFlags = HideFlags.HideAndDontSave;
                panel.visualTreeAsset = replacementTree;
                yield return WaitForDisplay(rig, b.PanelVersion);
                var reloaded = ReadDisplay(rig, sixWay);
                Assert.That(reloaded.Generation, Is.EqualTo(b.Generation));
                Assert.That(reloaded.PanelVersion, Is.Not.EqualTo(b.PanelVersion));
                foreach (var (oldColumn, newColumn) in Columns(b).Zip(Columns(reloaded), (old, current) => (old, current)))
                {
                    Assert.That(oldColumn.Image.panel, Is.Null);
                    Assert.That(newColumn.Image, Is.Not.SameAs(oldColumn.Image));
                    Assert.That(newColumn.Camera, Is.SameAs(oldColumn.Camera));
                    Assert.That(newColumn.CameraTarget, Is.SameAs(oldColumn.CameraTarget));
                }
                panel.visualTreeAsset = previousTree;
                yield return WaitForDisplay(rig, reloaded.PanelVersion);

                Assert.That(SceneManager.SetActiveScene(first), Is.True);
                yield return WaitForBinding(decal);
                yield return WaitForDisplay(rig);
                var returned = ReadDisplay(rig, decal);
                Assert.That(returned.Generation, Is.GreaterThan(reloaded.Generation));
                Assert.That(returned.Sample, Is.SameAs(a.Sample));
                AssertReleased(reloaded);
                TestContext.WriteLine($"Scene generations {a.Generation} → {b.Generation} → {returned.Generation}; " +
                    $"panel versions {b.PanelVersion} → {reloaded.PanelVersion} → {returned.PanelVersion}.");
            }
            finally
            {
                if (panel != null) panel.visualTreeAsset = previousTree;
                if (replacementTree != null) UnityEngine.Object.DestroyImmediate(replacementTree);
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                foreach (Scene scene in opened)
                    if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            }

            Scene OpenAdditive(string path)
            {
                Scene scene = SceneManager.GetSceneByPath(path);
                if (scene.isLoaded) return scene;
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                opened.Add(scene);
                return scene;
            }

            static IEnumerator WaitForDisplay(DistanceComparisonPresentation rig, int? previousPanelVersion = null)
            {
                for (int frame = 0; frame < 60; frame++)
                {
                    if (rig.TryGetDisplaySnapshot(out var snapshot) && snapshot.PanelVersion != previousPanelVersion &&
                        snapshot.Root?.panel != null && Columns(snapshot).All(column => column.MatchesBinding)) yield break;
                    EditorApplication.QueuePlayerLoopUpdate();
                    yield return null;
                }
                Assert.Fail("現在の比較世代が3列すべてに表示されませんでした。");
            }

            static DistanceComparisonPresentation.DisplaySnapshot ReadDisplay(DistanceComparisonPresentation rig, string path)
            {
                Assert.That(rig.TryGetDisplaySnapshot(out var snapshot), Is.True);
                Assert.That(snapshot.Sample.gameObject.scene.path, Is.EqualTo(path));
                Assert.That(snapshot.OutputCamera.enabled, Is.True);
                Assert.That(snapshot.Standard.Camera, Is.SameAs(rig.StandardCamera));
                Assert.That(snapshot.Logarithmic.Camera, Is.SameAs(rig.LogarithmicCamera));
                Assert.That(snapshot.Reference.Camera, Is.SameAs(rig.ReferenceView.GetComponent<Camera>()));
                Assert.That(snapshot.Root.Query<Image>().ToList().Count, Is.EqualTo(3));
                var columns = Columns(snapshot);
                var displayed = new Color32[columns.Length][];
                for (int index = 0; index < columns.Length; index++)
                {
                    var column = columns[index];
                    Assert.That(column.MatchesBinding, Is.True);
                    Assert.That(column.Camera.targetTexture, Is.SameAs(column.CameraTarget));
                    Assert.That(column.Image.image, Is.SameAs(column.CameraTarget));
                    Assert.That(PanelRenderer.FindPanelRenderer(column.Image), Is.SameAs(snapshot.Panel));
                    displayed[index] = ReadPixels(column.CameraTarget);
                }
                if (displayed.Any(IsUniformDisplay))
                {
                    string evidence = SaveDisplayFailure(snapshot, columns, displayed);
                    int missing = Array.FindIndex(displayed, IsUniformDisplay);
                    Assert.Fail($"{columns[missing].Camera.name} の通常表示ターゲットが単色です。 {evidence}");
                }
                return snapshot;
            }

            static void AssertReleased(DistanceComparisonPresentation.DisplaySnapshot snapshot)
            {
                Assert.That(snapshot.Standard.Camera == null && snapshot.Logarithmic.Camera == null, Is.True);
                foreach (var column in Columns(snapshot))
                {
                    Assert.That(column.CameraTarget == null, Is.True);
                    Assert.That(column.Image.image == null, Is.True);
                    Assert.That(column.Image.panel, Is.Null);
                }
            }

            static DistanceComparisonPresentation.DisplayedColumn[] Columns(DistanceComparisonPresentation.DisplaySnapshot snapshot) =>
                new[] { snapshot.Standard, snapshot.Logarithmic, snapshot.Reference };
        }

        private static bool IsUniformDisplay(Color32[] pixels) => pixels.All(pixel => pixel.Equals(pixels[0]));

        private static string DescribeDisplayPixels(Color32[] pixels) =>
            $"pixels={pixels.Length} corner={pixels[0]} different={pixels.Count(pixel => !pixel.Equals(pixels[0]))} " +
            $"floorGreen={pixels.Count(pixel => pixel.g > 110 && pixel.g > pixel.r * 1.4f && pixel.g > pixel.b * 1.4f)} " +
            $"projectionBlue={pixels.Count(pixel => pixel.b > 130 && pixel.b > pixel.r * 1.4f)}";

        private static string DescribeDisplayCamera(Camera camera) =>
            $"{camera.name} entity={EntityId.ToULong(camera.GetEntityId())} enabled={camera.isActiveAndEnabled} scene={camera.gameObject.scene.path} " +
            $"cameraSceneMask=0x{camera.overrideSceneCullingMask:X16} cameraObjectMask=0x{camera.gameObject.sceneCullingMask:X16} " +
            $"layerMask=0x{camera.cullingMask:X8} position={camera.transform.position:R} rotation={camera.transform.rotation:R} " +
            $"near={camera.nearClipPlane:R} far={camera.farClipPlane:R} fov={camera.fieldOfView:R} aspect={camera.aspect:R} " +
            $"clear={camera.clearFlags} background={camera.backgroundColor} renderer={camera.GetUniversalAdditionalCameraData().scriptableRenderer?.GetType().Name} " +
            $"target={camera.targetTexture?.GetEntityId()} targetDepth={camera.targetTexture?.depthStencilFormat}";

        private static string SaveDisplayFailure(DistanceComparisonPresentation.DisplaySnapshot snapshot,
            DistanceComparisonPresentation.DisplayedColumn[] columns, Color32[][] displayed)
        {
            string directory = Path.Combine("TestResults", "DecalDisplayGeneration",
                $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            var summary = new List<string>
            {
                $"scene={snapshot.Sample.gameObject.scene.path} generation={snapshot.Generation} panelVersion={snapshot.PanelVersion} " +
                $"frame={Time.frameCount} renderedFrame={Time.renderedFrameCount} pipeline={GraphicsSettings.currentRenderPipeline?.name}",
                $"backendGeneration={RadialSceneBatchRendererService.BackendGeneration} " +
                $"brgActive={RadialSceneBatchRendererService.IsActive} residents={RadialSceneBatchRendererService.ResidentInstanceCount}",
                $"sampleSceneMask=0x{EditorSceneManager.GetSceneCullingMask(snapshot.Sample.gameObject.scene):X16} " +
                $"gameViewBit=0x{SceneCullingMasks.GameViewObjects:X16}",
            };
            const BindingFlags staticFields = BindingFlags.Static | BindingFlags.NonPublic;
            var service = typeof(RadialSceneBatchRendererService);
            string[] names = { "standard", "logarithmic", "cpu" };
            Transform[] roots = { snapshot.Sample.StandardRoot, snapshot.Sample.LogarithmicRoot };
            try
            {
                for (int index = 0; index < columns.Length; index++)
                {
                    var column = columns[index];
                    summary.Add($"initial-{names[index]} test-read: {DescribeDisplayPixels(displayed[index])} " +
                        $"{DescribeDisplayCamera(column.Camera)} imageTarget={column.ImageTarget?.GetEntityId()} " +
                        $"matchesBinding={column.MatchesBinding}");
                    Color32[] saved = ComparisonCapture.Read(column.CameraTarget, out byte[] png);
                    File.WriteAllBytes(Path.Combine(directory, $"initial-{names[index]}.png"), png);
                    summary.Add($"initial-{names[index]} capture-read: {DescribeDisplayPixels(saved)} testReadMatches={displayed[index].SequenceEqual(saved)}");
                    object[] culling = { RadialBatchViewKey.FromCamera(column.Camera), 0, 0, 0 };
                    object found = service.GetMethod("TryGetCameraCullingDiagnosticsForView", staticFields)?.Invoke(null, culling);
                    summary.Add($"{names[index]} brgCulling={found} sequence={culling[1]} visible={culling[2]} commands={culling[3]}");
                    if (index >= roots.Length) continue;
                    foreach (MeshRenderer renderer in roots[index].GetComponentsInChildren<MeshRenderer>(true))
                    {
                        GameObject owner = renderer.gameObject;
                        const BindingFlags instanceFields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                        object backend = service.GetField("s_Backend", staticFields)?.GetValue(null);
                        var ownership = backend?.GetType().GetField("m_Ownership", instanceFields)?.GetValue(backend) as IEnumerable;
                        string owned = ownership == null ? "unavailable" : ownership.Cast<object>().Any(item =>
                            ReferenceEquals(item.GetType().GetField("Renderer", instanceFields)?.GetValue(item), renderer)).ToString();
                        summary.Add($"{names[index]} surface={owner.name} layer={owner.layer} objectMask=0x{owner.sceneCullingMask:X16} " +
                            $"maskOverlap=0x{column.Camera.overrideSceneCullingMask & owner.sceneCullingMask:X16} " +
                            $"layerIncluded={(column.Camera.cullingMask & (1 << owner.layer)) != 0} " +
                            $"active={owner.activeInHierarchy} hidden={SceneVisibilityManager.instance.IsHidden(owner)} " +
                            $"enabled={renderer.enabled} forceRenderingOff={renderer.forceRenderingOff} brgOwned={owned} " +
                            $"shader={renderer.sharedMaterial?.shader?.name} bounds={renderer.bounds}");
                    }
                }

                if (IsUniformDisplay(displayed[0]))
                {
                    // 通常表示の不合格は保持し、同じカメラを1回描き直した結果は対照としてのみ保存します。
                    snapshot.Standard.Camera.Render();
                    Color32[] control = ComparisonCapture.Read(snapshot.Standard.CameraTarget, out byte[] png);
                    File.WriteAllBytes(Path.Combine(directory, "control-standard-render-once.png"), png);
                    summary.Add($"explicit standard Camera.Render without settings changes: {DescribeDisplayPixels(control)}");
                }
            }
            catch (Exception exception) { summary.Add("diagnostic error: " + exception); }
            File.WriteAllLines(Path.Combine(directory, "display.txt"), summary);
            TestContext.WriteLine(directory);
            return directory;
        }

        [UnityTest]
        public IEnumerator CameraRoundTripRestoresThreeImages()
        {
            const string path = Verification + "Examples/Axes_Motion.unity";
            Scene previous = SceneManager.GetActiveScene();
            Assert.That(SceneManager.GetSceneByPath(path).isLoaded, Is.False);
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                Assert.That(SceneManager.SetActiveScene(scene), Is.True);
                yield return WaitForBinding(path);
                var rig = Component<DistanceComparisonPresentation>(SceneManager.GetSceneByPath(Cameras));
                var eye = rig.LogarithmicCamera.GetComponent<Omni.Logical.Transform>();
                var start = eye.LocalPosition;
                string folder = System.IO.Path.Combine("TestResults", "ComparisonCameraRoundTrip",
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
                var first = ComparisonCapture.Take(rig, System.IO.Path.Combine(folder, "A"));
                Assert.That(first.CpuHits, Is.GreaterThan(0));
                Assert.That(ComparisonAxisEvaluation.Evaluate(first, true, true).Passed, Is.True);
                float standardStart = rig.StandardCamera.transform.localPosition.x;
                Assert.That(Omni.Logical.Scalar.TryFromDouble(0.15, out var offset), Is.True);
                Assert.That(Omni.Logical.Scalar.TryAdd(start.X, offset, out var x), Is.True);
                try
                {
                    eye.LocalPosition = new Omni.Logical.Vector3(x, start.Y, start.Z);
                    eye.SyncUnityTransform();
                    yield return WaitForCameraX(rig.StandardCamera, standardStart + 0.15f);
                    Assert.That(rig.StandardCamera.transform.localPosition.x, Is.EqualTo(standardStart + 0.15f).Within(1e-5f));
                    var moved = ComparisonCapture.Take(rig, System.IO.Path.Combine(folder, "B"));
                    Assert.That(moved.CpuHits, Is.GreaterThan(0));
                    Assert.That(ComparisonAxisEvaluation.Evaluate(moved, true, true).Passed, Is.True);
                    int[] differences = Changes(first, moved);
                    Assert.That(differences, Is.All.GreaterThan(100));
                    eye.LocalPosition = start;
                    eye.SyncUnityTransform();
                    yield return WaitForCameraX(rig.StandardCamera, standardStart);
                    Assert.That(rig.StandardCamera.transform.localPosition.x, Is.EqualTo(standardStart).Within(1e-5f));
                    var returned = ComparisonCapture.Take(rig, System.IO.Path.Combine(folder, "A-return"));
                    int[] restored = Changes(first, returned);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "pixels.txt"),
                        $"A->B: {string.Join(", ", differences)}\nA->A-return: {string.Join(", ", restored)}\n");
                    TestContext.WriteLine(folder);
                    Assert.That(restored, Is.All.EqualTo(0));
                }
                finally
                {
                    if (eye != null)
                    {
                        eye.LocalPosition = start;
                        eye.SyncUnityTransform();
                    }
                }
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            }

            static int[] Changes(ComparisonCapture a, ComparisonCapture b)
            {
                static int Count(Color32[] first, Color32[] second) =>
                    first.Where((pixel, index) => !pixel.Equals(second[index])).Count();
                return new[] { Count(a.Standard, b.Standard), Count(a.Logarithmic, b.Logarithmic),
                    Count(a.Reference, b.Reference) };
            }

            static IEnumerator WaitForCameraX(Camera camera, float expected)
            {
                for (int frame = 0; frame < 10 && Mathf.Abs(camera.transform.localPosition.x - expected) > 1e-5f; frame++)
                {
                    EditorApplication.QueuePlayerLoopUpdate();
                    yield return null;
                }
            }
        }

        [UnityTest]
        public IEnumerator MotionScrubberUpdatesTheThreeDisplayedImagesAndReturnsToRest()
        {
            Scene previous = SceneManager.GetActiveScene();
            Assert.That(SceneManager.GetSceneByPath(Motion).isLoaded, Is.False);
            Scene scene = EditorSceneManager.OpenScene(Motion, OpenSceneMode.Additive);
            try
            {
                Assert.That(SceneManager.SetActiveScene(scene), Is.True);
                yield return AssertMotionScrubber();
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            }
        }

        [UnityTest]
        public IEnumerator MotionScrubberInPlayModeStartsStillAndRestoresAllThreeImages()
        {
            Assert.That(EditorSceneManager.playModeStartScene, Is.Null);
            Assert.That(SceneManager.GetActiveScene().path, Is.Empty, "テストランナーの一時シーンで実行します。");
            Assert.That(SceneManager.GetSceneByPath(Motion).isLoaded, Is.False);
            Scene scene = EditorSceneManager.OpenScene(Motion, OpenSceneMode.Additive);
            SessionState.SetBool(MotionPlayOwnsScene, true);
            Assert.That(SceneManager.SetActiveScene(scene), Is.True);
            yield return new EnterPlayMode();
            Assert.That(Application.isPlaying, Is.True);
            yield return AssertMotionScrubber();
            yield return new ExitPlayMode();
        }

        [UnityTearDown]
        public IEnumerator RestoreMotionPlayMode()
        {
            if (TestContext.CurrentContext.Test.MethodName != nameof(MotionScrubberInPlayModeStartsStillAndRestoresAllThreeImages))
                yield break;
            if (!SessionState.GetBool(MotionPlayOwnsScene, false)) yield break;
            if (Application.isPlaying) yield return new ExitPlayMode();
            SessionState.EraseBool(MotionPlayOwnsScene);
            Scene scene = SceneManager.GetSceneByPath(Motion);
            if (scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
        }

        private static IEnumerator AssertMotionScrubber()
        {
            yield return WaitForBinding(Motion);
            var rig = Component<DistanceComparisonPresentation>(SceneManager.GetSceneByPath(Cameras));
            var rootField = typeof(DistanceComparisonPresentation).GetField("m_Root",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Slider slider = null;
            for (int frame = 0; frame < 30 && (slider == null || rig.ReferenceView.LastImage == null); frame++)
            {
                yield return null;
                slider = (rootField?.GetValue(rig) as VisualElement)?.Q<Slider>("comparison-motion-time");
            }
            Assert.That(slider, Is.Not.Null);
            Assert.That(slider.panel, Is.Not.Null);
            Assert.That(slider.value, Is.Zero);
            Assert.That(rig.ReferenceView.LastImage.HitPixels, Is.GreaterThan(0));
            Color32[] standardAtRest = ReadPixels(rig.StandardCamera.targetTexture);
            Color32[] logarithmicAtRest = ReadPixels(rig.LogarithmicCamera.targetTexture);
            byte[] cpuAtRest = rig.ReferenceView.LastImage.Pixels.ToArray();
            Assert.That(standardAtRest.Any(pixel => !pixel.Equals(standardAtRest[0])), Is.True);
            Assert.That(logarithmicAtRest.Any(pixel => !pixel.Equals(logarithmicAtRest[0])), Is.True);

            if (Application.isPlaying)
            {
                // 以前の自動再生なら、少なくとも一度は次の姿勢へ進む時間を観測する。
                double deadline = Time.realtimeSinceStartupAsDouble + 0.75;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    yield return null;
                    Assert.That(rig.ReferenceView.LastImage.Pixels.SequenceEqual(cpuAtRest), Is.True);
                }
                Assert.That(ReadPixels(rig.StandardCamera.targetTexture).SequenceEqual(standardAtRest), Is.True);
                Assert.That(ReadPixels(rig.LogarithmicCamera.targetTexture).SequenceEqual(logarithmicAtRest), Is.True);
            }

            slider.value = 0.5f;
            for (int frame = 0; frame < 30 && cpuAtRest.SequenceEqual(rig.ReferenceView.LastImage.Pixels); frame++)
                yield return null;
            int standardChanged = CountDifferences(standardAtRest, ReadPixels(rig.StandardCamera.targetTexture));
            int logarithmicChanged = CountDifferences(logarithmicAtRest, ReadPixels(rig.LogarithmicCamera.targetTexture));
            Assert.That(standardChanged, Is.GreaterThan(100));
            Assert.That(logarithmicChanged, Is.GreaterThan(100));
            Assert.That(rig.ReferenceView.LastImage.Pixels.SequenceEqual(cpuAtRest), Is.False);
            TestContext.WriteLine($"PlayMode={Application.isPlaying}; 0 → 0.5 s: {standardChanged} standard pixels, " +
                $"{logarithmicChanged} logarithmic pixels changed; CPU image changed.");

            slider.value = 1f;
            for (int frame = 0; frame < 30 && !cpuAtRest.SequenceEqual(rig.ReferenceView.LastImage.Pixels); frame++)
                yield return null;
            Assert.That(ReadPixels(rig.StandardCamera.targetTexture).SequenceEqual(standardAtRest), Is.True);
            Assert.That(ReadPixels(rig.LogarithmicCamera.targetTexture).SequenceEqual(logarithmicAtRest), Is.True);
            Assert.That(rig.ReferenceView.LastImage.Pixels.SequenceEqual(cpuAtRest), Is.True);
            TestContext.WriteLine("0 → 1 s: all three images match.");

            static int CountDifferences(Color32[] first, Color32[] second) =>
                first.Where((pixel, index) => !pixel.Equals(second[index])).Count();
        }

        private static Color32[] ReadPixels(RenderTexture source)
        {
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = source;
                image.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        [UnityTest]
        public IEnumerator BakedRoom_VisibilityResetDoesNotRevealTheStandardSurfacesOrCpuDisplay()
        {
            const string baked = Verification + "Examples/Lighting_BakedRoom.unity";
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            Scene room = SceneManager.GetSceneByPath(baked);
            bool openedHere = !room.isLoaded;
            try
            {
                if (openedHere) room = EditorSceneManager.OpenScene(baked, OpenSceneMode.Additive);
                Assert.That(SceneManager.SetActiveScene(room), Is.True);
                yield return WaitForBinding(baked);
                var rig = Component<DistanceComparisonPresentation>(SceneManager.GetSceneByPath(Cameras));
                var visibility = SceneVisibilityManager.instance;
                GameObject[] standard = rig.Sample.StandardRoot.GetComponentsInChildren<MeshRenderer>()
                    .Select(renderer => renderer.gameObject).ToArray();
                GameObject[] logarithmic = rig.Sample.LogarithmicRoot.GetComponentsInChildren<MeshRenderer>()
                    .Select(renderer => renderer.gameObject).ToArray();
                GameObject[] excluded = standard.Append(rig.ReferenceView.Display.gameObject).ToArray();
                Assert.That(standard, Is.Not.Empty);
                Assert.That(logarithmic, Is.Not.Empty);
                Assert.That(excluded.All(target => visibility.IsHidden(target)), Is.True);

                visibility.Show(excluded, false);
                Assert.That(excluded.Any(target => !visibility.IsHidden(target)), Is.True);
                for (int frame = 0; frame < 10 && excluded.Any(target => !visibility.IsHidden(target)); frame++)
                    yield return null;

                Assert.That(excluded.All(target => visibility.IsHidden(target)), Is.True);
                Assert.That(logarithmic.All(target => !visibility.IsHidden(target)), Is.True);
                Assert.That(room.isDirty, Is.False);
            }
            finally
            {
                if (openedHere && room.IsValid() && room.isLoaded) EditorSceneManager.CloseScene(room, true);
                RestoreScenes(previous);
            }
        }

        [UnityTest]
        public IEnumerator AssetOpen_ReusesAndDisconnectsScenesWithoutDiscardingEdits()
        {
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            Assert.That(previous.All(scene => !string.IsNullOrEmpty(scene.path)), Is.True);
            Assert.That(Enumerable.Range(0, SceneManager.sceneCount).All(index => !SceneManager.GetSceneAt(index).isDirty), Is.True);
            string id = Guid.NewGuid().ToString("N");
            string alternate = Verification + $"Examples/__Comparison_{id}.unity";
            string manual = Verification + $"SharedScenes/__Manual_{id}.unity";
            string extra = Verification + $"SharedScenes/__Extra_{id}.unity";
            try
            {
                Scene manuallyOpened = CreateFixtureScene(manual, NewSceneMode.Single);
                var manualHandle = manuallyOpened.handle;
                EditorSceneManager.CloseScene(CreateFixtureScene(extra, NewSceneMode.Additive), true);
                Assert.That(AssetDatabase.CopyAsset(Distance, alternate), Is.True);
                Scene draft = EditorSceneManager.OpenScene(alternate, OpenSceneMode.Additive);
                OmniComparisonSample sample = Component<OmniComparisonSample>(draft);
                using (var serialized = new SerializedObject(sample))
                {
                    SerializedProperty dependencies = serialized.FindProperty("m_SharedScenes");
                    dependencies.arraySize = 3;
                    dependencies.GetArrayElementAtIndex(1).FindPropertyRelative("m_Asset").objectReferenceValue = AssetDatabase.LoadAssetAtPath<SceneAsset>(manual);
                    dependencies.GetArrayElementAtIndex(2).FindPropertyRelative("m_Asset").objectReferenceValue = AssetDatabase.LoadAssetAtPath<SceneAsset>(extra);
                    serialized.FindProperty("m_TitleJapanese").stringValue = "追加シーンの比較";
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                sample.LogarithmicRoot.name = "Alternate logarithmic subject";
                Assert.That(EditorSceneManager.SaveScene(draft), Is.True);
                EditorSceneManager.CloseScene(draft, true);

                OpenAsset(alternate);
                yield return WaitForBinding(alternate);

                Scene cameraScene = SceneManager.GetSceneByPath(Cameras);
                Scene subjects = SceneManager.GetActiveScene();
                Assert.That(SceneManager.sceneCount, Is.EqualTo(4));
                Assert.That(SceneManager.GetSceneByPath(manual).handle, Is.EqualTo(manualHandle));
                Assert.That(SceneManager.GetSceneByPath(extra).isLoaded, Is.True);
                Assert.That(subjects.isDirty || cameraScene.isDirty, Is.False);
                DistanceComparisonPresentation rig = Component<DistanceComparisonPresentation>(cameraScene);
                Camera prior = rig.LogarithmicCamera;
                Assert.That(prior.transform.parent.name, Is.EqualTo("Alternate logarithmic subject"));
                Omni.Editor.Manager.OmniRenderingModeAutoApply.ApplyToLoadedScenes();
                Assert.That(Omni.Logical.WarpCameraSelection.IsSelectableWarpCamera(prior), Is.True);
                Assert.That(cameraScene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                    .Any(Omni.Logical.WarpCameraSelection.IsSelectableWarpCamera), Is.False);

                OpenAsset(alternate);
                yield return null;
                Assert.That(rig.LogarithmicCamera, Is.SameAs(prior));
                Component<OmniComparisonSample>(subjects).gameObject.name = "Retained unsaved edit";
                EditorSceneManager.MarkSceneDirty(subjects);

                OpenAsset(Distance);
                yield return WaitForBinding(Distance);
                Assert.That(rig, Is.SameAs(Component<DistanceComparisonPresentation>(SceneManager.GetSceneByPath(Cameras))));
                Assert.That(prior == null, Is.True);
                Assert.That(rig.StandardCamera.gameObject.scene.path, Is.EqualTo(Distance));
                Assert.That(rig.ReferenceView.Source, Is.SameAs(rig.LogarithmicCamera));
                Assert.That(rig.ReferenceView.SceneRoot, Is.SameAs(rig.Sample.LogarithmicRoot));
                Assert.That(EditorSceneManager.GetSceneCullingMask(subjects) & rig.StandardCamera.overrideSceneCullingMask, Is.Zero);
                Assert.That(subjects.isDirty && subjects.isLoaded, Is.True);
                Assert.That(Component<OmniComparisonSample>(subjects).gameObject.name, Is.EqualTo("Retained unsaved edit"));
                Assert.That(SceneManager.GetSceneByPath(manual).handle, Is.EqualTo(manualHandle));
                Assert.That(SceneManager.GetSceneByPath(extra).isLoaded, Is.False);

                // ディスクに保存済みの依存参照を再解決させ、アセット名がエラーに残ることも確かめます。
                EditorSceneManager.CloseScene(subjects, true);
                Assert.That(AssetDatabase.DeleteAsset(extra), Is.True);
                string sampleName = System.IO.Path.GetFileNameWithoutExtension(alternate);
                string assetName = System.IO.Path.GetFileName(extra);
                LogAssert.Expect(LogType.Error, $"[Omni] {sampleName} の比較を開けません。必須の共通シーン「{assetName}」が見つかりません。");
                OpenAsset(alternate);
                for (int frame = 0; frame < 10 && SceneManager.GetActiveScene().path != alternate; frame++)
                    yield return null;
                Assert.That(SceneManager.GetActiveScene().path, Is.EqualTo(alternate));
                Assert.That(rig.Sample, Is.Null);
                Assert.That(rig.TryGetDisplaySnapshot(out _), Is.False);
                Assert.That(SceneManager.GetSceneByPath(manual).handle, Is.EqualTo(manualHandle));
            }
            finally
            {
                foreach (string path in new[] { alternate, extra, manual })
                {
                    Scene scene = SceneManager.GetSceneByPath(path);
                    if (scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
                }
                RestoreScenes(previous);
                foreach (string path in new[] { alternate, extra, manual })
                {
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null) AssetDatabase.DeleteAsset(path);
                }
            }
        }

        // 名前の無い Scene だけが開いていたとき、控えは空です。空の控えは復元に渡せないので、名前の無い Scene を作り直します。
        private static void RestoreScenes(SceneSetup[] previous)
        {
            if (previous.Length != 0) EditorSceneManager.RestoreSceneManagerSetup(previous);
            else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        private static IEnumerator WaitForBinding(string path)
        {
            for (int frame = 0; frame < 60; frame++)
            {
                Scene shared = SceneManager.GetSceneByPath(Cameras);
                if (shared.isLoaded && Component<DistanceComparisonPresentation>(shared).Sample?.gameObject.scene.path == path)
                    yield break;
                yield return null;
            }
            Assert.Fail($"比較が接続されませんでした。{path}");
        }

        private static T Component<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().Select(root => root.GetComponent<T>()).Single(component => component != null);

        private static void OpenAsset(string path) =>
            Assert.That(AssetDatabase.OpenAsset(AssetDatabase.LoadAssetAtPath<SceneAsset>(path)), Is.True, path);

        private static Scene CreateFixtureScene(string path, NewSceneMode mode)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, mode);
            Assert.That(EditorSceneManager.SaveScene(scene, path), Is.True);
            return scene;
        }
    }
}
