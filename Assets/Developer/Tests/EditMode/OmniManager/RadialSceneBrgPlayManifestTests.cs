using System.Collections.Generic;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Play中のmanifest検証の契約です。Editモードの準備（ExitingEditMode）は、Playへ入る前に同じ検証を通して
    /// 結果を確定させるので、この検証が副作用を持たず、失敗理由を返すことが前提になります。
    /// </summary>
    public sealed class RadialSceneBrgPlayManifestTests
    {
        [TestCase(false, true, false, true)]
        [TestCase(false, false, false, false)]
        [TestCase(false, true, true, false)]
        [TestCase(true, true, false, false)]
        public void SceneProcessing_RecognizesOnlyEditorPlayContext(
            bool hasBuildReport, bool playRequested, bool buildInProgress, bool expected)
        {
            Assert.That(RadialBrgSceneManifestBuildProcessor.IsEditorPlaySceneProcessing(
                hasBuildReport, playRequested, buildInProgress), Is.EqualTo(expected));
        }

        [Test]
        public void SceneProcessing_RecognizesEnabledRadialCameraInProcessedScene()
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var owner = new GameObject("Processed Scene Camera");
                SceneManager.MoveGameObjectToScene(owner, scene);
                owner.AddComponent<Camera>();
                Assert.That(RadialBrgSceneManifestBuildProcessor.SceneContainsEnabledRadialCamera(scene), Is.False);

                var radial = owner.AddComponent<RadialCamera>();
                Assert.That(RadialBrgSceneManifestBuildProcessor.SceneContainsEnabledRadialCamera(scene), Is.True);

                radial.enabled = false;
                Assert.That(RadialBrgSceneManifestBuildProcessor.SceneContainsEnabledRadialCamera(scene), Is.False);
                radial.enabled = true;
                owner.SetActive(false);
                Assert.That(RadialBrgSceneManifestBuildProcessor.SceneContainsEnabledRadialCamera(scene), Is.False);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void StandardPlayer_AdditiveManifestsRequireConsistentProjectionAndOverrides()
        {
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            Assert.That(pipeline, Is.Not.Null);
            var previous = RadialSceneBatchRendererService.CaptureManifestStateForTests();
            RadialSceneBatchRendererService.ResetManifestStateForTests();
            var objects = new List<Object>();
            try
            {
                var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
                objects.Add(material);
                var feature = ScriptableObject.CreateInstance<RenderObjects>();
                objects.Add(feature);
                var plan = new StandardBrgOverridePlan(pipeline);
                plan.Add(feature, material, material.shader, 0, default);
                var entry = new RadialBrgMaterialManifestEntry();
                entry.Initialize(material, material, "test");
                var entries = new List<RadialBrgMaterialManifestEntry> { entry };
                var owner = new GameObject("First BRG scene");
                objects.Add(owner);
                owner.SetActive(false);
                var first = owner.AddComponent<RadialBrgSceneManifest>();
                first.InitializeForBuild(entries, standardPlans: new List<StandardBrgOverridePlan> { plan });
                // Unity の複製を経た参照と、追加読み込み側の独立したリストを照合する。
                var copy = Object.Instantiate(owner);
                objects.Add(copy);
                var second = copy.GetComponent<RadialBrgSceneManifest>();
                owner.SetActive(true);
                copy.SetActive(true);
                var loaded = new[] { first, second };
                Assert.That(RadialBrgMaterialManifest.TryCreateMerged(loaded, out var merged, out string reason),
                    Is.True, reason);
                objects.Add(merged);
                Assert.That(merged.Entries.Count, Is.EqualTo(1));
                Assert.That(plan.Matches(merged.StandardOverrides), Is.True);

                void Reject(List<StandardBrgOverridePlan> plans)
                {
                    second.InitializeForBuild(entries, standardPlans: plans);
                    bool ok = RadialBrgMaterialManifest.TryCreateMerged(loaded, out var result, out string failure,
                        out bool noEntries);
                    if (result != null) objects.Add(result);
                    Assert.That(ok, Is.False);
                    Assert.That(noEntries, Is.False);
                    Assert.That(failure, Is.Not.Empty);
                }
                Reject(new List<StandardBrgOverridePlan> { new StandardBrgOverridePlan(pipeline) });
                Reject(new List<StandardBrgOverridePlan>());
                Reject(null);
                copy.SetActive(false);
                Assert.That(RadialBrgMaterialManifest.TryCreateMerged(loaded, out var remaining, out reason),
                    Is.True, reason);
                objects.Add(remaining);
                Assert.That(plan.Matches(remaining.StandardOverrides), Is.True);
            }
            finally
            {
                for (int i = objects.Count - 1; i >= 0; i--) Object.DestroyImmediate(objects[i]);
                RadialSceneBatchRendererService.ResetManifestStateForTests();
                RadialSceneBatchRendererService.RestoreManifestStateForTests(previous);
            }
        }

        [Test]
        public void ValidateLoadedPlayManifest_MissingManifestFailsWithReason()
        {
            bool valid = RadialSceneBrgEditorIntegration.TryValidateLoadedPlayManifest(null, out string reason);

            Assert.That(valid, Is.False);
            StringAssert.Contains("manifest is missing", reason);
        }
    }
}
