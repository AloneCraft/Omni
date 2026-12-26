using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 「Forward／Forward+ の照明の経路」の検証 Scene（標準の URP/Lit を、通常の Renderer と素の BatchRendererGroup で描く）の契約。
    /// Omni（Radial・Scene BRG）を一切通さない Scene であること、光源と経路の構成、判定の論理を確かめます。
    /// </summary>
    public sealed class ForwardLightingPathsSceneTests
    {
        [Test]
        public void Scene_IsPlainUrp_WithNoRadialAndNoExternalAssets()
        {
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene scene = EditorSceneManager.OpenScene(ForwardLightingPathsVerification.ScenePath, OpenSceneMode.Single);
                GameObject[] roots = scene.GetRootGameObjects();

                // 標準の URP だけで組む（Radial の部品が入ると「標準でも同じか」の証拠にならない）。
                Assert.That(roots.SelectMany(root => root.GetComponentsInChildren<RadialCamera>(true)), Is.Empty);
                Assert.That(roots.SelectMany(root => root.GetComponentsInChildren<Omni.Logical.Transform>(true)), Is.Empty);
                Assert.That(roots.SelectMany(root => root.GetComponentsInChildren<Omni.BatchRendering.RadialSceneBatchRendererExclusion>(true)), Is.Empty);

                // 参照は Omni の本体、検証用の共通の置き場、検証用の飛行カメラの置き場、Unity の組み込み・package だけ。
                string root0 = OmniProductPaths.Root + "/";
                string verificationRoot = OmniVerificationPaths.Root + "/";
                foreach (string dependency in AssetDatabase.GetDependencies(ForwardLightingPathsVerification.ScenePath, true))
                {
                    bool allowed = dependency.StartsWith(root0, System.StringComparison.Ordinal) ||
                        dependency.StartsWith(verificationRoot, System.StringComparison.Ordinal) ||
                        dependency.StartsWith("Assets/Omni/Experimental/Core/Exploration/DemoCamera/", System.StringComparison.Ordinal) ||
                        dependency.StartsWith("Packages/", System.StringComparison.Ordinal) ||
                        dependency.StartsWith("Library/unity default resources", System.StringComparison.Ordinal) ||
                        dependency == ForwardLightingPathsVerification.ScenePath;
                    Assert.That(allowed, Is.True, "本体の外の資産を参照しています: " + dependency);
                }

                // Missing な Script が無い。
                foreach (GameObject go in roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject))
                {
                    Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go), Is.Zero, go.name);
                }
            }
            finally
            {
                Restore(setup);
            }
        }

        [Test]
        public void Scene_HasTwoLanes_StandardRenderersAndPlainBrg_WithTheSameShapes()
        {
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene scene = EditorSceneManager.OpenScene(ForwardLightingPathsVerification.ScenePath, OpenSceneMode.Single);
                GameObject laneA = scene.GetRootGameObjects().Single(r => r.name == ForwardLightingPathsVerification.LaneAName);
                GameObject laneB = scene.GetRootGameObjects().Single(r => r.name == ForwardLightingPathsVerification.LaneBName);

                MeshRenderer[] renderers = laneA.GetComponentsInChildren<MeshRenderer>(true);
                Assert.That(renderers.Length, Is.EqualTo(3));
                foreach (MeshRenderer renderer in renderers)
                {
                    Assert.That(renderer.sharedMaterial.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
                    Assert.That(renderer.receiveShadows, Is.True);
                }

                // B は Renderer を持たず、素の BRG の Fixture だけが同じ形・同じ Material で描く。
                Assert.That(laneB.GetComponentsInChildren<Renderer>(true), Is.Empty);
                PlainBrgLightingFixture fixture = laneB.GetComponent<PlainBrgLightingFixture>();
                Assert.That(fixture, Is.Not.Null);
                Assert.That(fixture.ItemCount, Is.EqualTo(renderers.Length));
                SerializedObject serialized = new SerializedObject(fixture);
                SerializedProperty items = serialized.FindProperty("items");
                Assert.That(items.arraySize, Is.EqualTo(renderers.Length));
                for (int i = 0; i < items.arraySize; i++)
                {
                    SerializedProperty item = items.GetArrayElementAtIndex(i);
                    Assert.That(item.FindPropertyRelative("mesh").objectReferenceValue, Is.Not.Null, "item " + i);
                    Assert.That(item.FindPropertyRelative("material").objectReferenceValue,
                        Is.SameAs(renderers[0].sharedMaterial), "A と B は同じ Material を使う: item " + i);
                    Assert.That(item.FindPropertyRelative("anchor").objectReferenceValue, Is.Not.Null, "item " + i);
                }
            }
            finally
            {
                Restore(setup);
            }
        }

        [Test]
        public void Scene_HasMainPointAndSpotLights_AllRealtimeWithShadows_AndTwoCamerasForTheTwoRenderers()
        {
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene scene = EditorSceneManager.OpenScene(ForwardLightingPathsVerification.ScenePath, OpenSceneMode.Single);
                Light[] lights = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Light>(true)).ToArray();
                Assert.That(lights.Count(l => l.type == LightType.Directional), Is.EqualTo(1));
                Assert.That(lights.Count(l => l.type == LightType.Point), Is.EqualTo(1));
                Assert.That(lights.Count(l => l.type == LightType.Spot), Is.EqualTo(2));
                // 追加ライトは物体ごとの上限（URP の既定 4）以内に収める。Forward の通常 Renderer が灯を落とさない前提。
                Assert.That(lights.Count(l => l.type != LightType.Directional), Is.LessThanOrEqualTo(4));
                foreach (Light light in lights)
                {
                    Assert.That(light.shadows, Is.Not.EqualTo(LightShadows.None), light.name);
                    Assert.That(light.lightmapBakeType, Is.EqualTo(LightmapBakeType.Realtime), light.name);
                }

                ForwardLightingPathsController controller =
                    Object.FindAnyObjectByType<ForwardLightingPathsController>();
                Assert.That(controller, Is.Not.Null);
                Assert.That(controller.ForwardCamera.name, Is.EqualTo(ForwardLightingPathsVerification.ForwardCameraName));
                Assert.That(controller.ForwardPlusCamera.name, Is.EqualTo(ForwardLightingPathsVerification.ForwardPlusCameraName));
                Assert.That(controller.ForwardCamera, Is.Not.SameAs(controller.ForwardPlusCamera));
                // 経路の選択は保存せず（既定の -1）、Play と撮影が TrySelect で行う。
                Assert.That(controller.ForwardPlusCamera.TryGetComponent(out OmniVerificationPipelineScope pipelineScope), Is.True);
                Assert.That(pipelineScope.PipelineAsset, Is.Not.Null);
            }
            finally
            {
                Restore(setup);
            }
        }

        [Test]
        public void Judge_SaysForwardDoesNotLightPlainBrg_AndForwardPlusDoes()
        {
            var samples = new List<ForwardLightingPathsVerification.Sample>();
            foreach ((string mode, float b) in new[] { ("Forward", 0f), ("ForwardPlus", 0.04f) })
            {
                samples.Add(Sample(mode, "None", true, 0.001f, 0.001f));
                samples.Add(Sample(mode, "All", true, 0.12f, 0.001f + b * 3f, drawn: true));
                samples.Add(Sample(mode, "Main", true, 0.05f, 0.001f + 0.045f));
                samples.Add(Sample(mode, "Point", true, 0.04f, 0.001f + b));
                samples.Add(Sample(mode, "Spot", true, 0.035f, 0.001f + b));
                samples.Add(Sample(mode, "Main", false, 0.052f, 0.047f, 0.01f, 0.01f));
                samples.Add(Sample(mode, "Point", false, 0.042f, 0.001f + b, 0.015f, b > 0 ? 0.015f : 0f));
                samples.Add(Sample(mode, "Spot", false, 0.039f, 0.001f + b, 0.013f, b > 0 ? 0.013f : 0f));
            }

            ForwardLightingPathsVerification.Result result = ForwardLightingPathsVerification.Judge("test", samples);
            Assert.That(result.valid, Is.True, string.Join("\n", result.summary));
            Assert.That(Verdict(result, "Forward", "Point", "contribution"), Does.Contain("当たりません"));
            Assert.That(Verdict(result, "Forward", "Spot", "contribution"), Does.Contain("当たりません"));
            Assert.That(Verdict(result, "Forward", "Main", "contribution"), Does.Contain("当たります"));
            Assert.That(Verdict(result, "ForwardPlus", "Point", "contribution"), Does.Contain("当たります"));
            Assert.That(Verdict(result, "ForwardPlus", "Spot", "shadow"), Does.Contain("出ます"));
            Assert.That(Verdict(result, "Forward", "Point", "shadow"), Does.Contain("出ません"));
        }

        [Test]
        public void Judge_IsInvalid_WhenThePlainBrgWasNeverDrawn()
        {
            var samples = new List<ForwardLightingPathsVerification.Sample>
            {
                Sample("Forward", "None", true, 0.001f, 0.001f),
                // BRG が Camera の視点で一度も呼ばれていない（背景だけの画像を合格の証拠にしない）。
                Sample("Forward", "All", true, 0.12f, 0.001f, drawn: false),
            };

            ForwardLightingPathsVerification.Result result = ForwardLightingPathsVerification.Judge("test", samples);
            Assert.That(result.valid, Is.False);
        }

        [Test]
        public void PlainBrgFixture_BuildsAndCountsDraws_WhenAGraphicsDeviceExists()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("Graphics device が無い環境では BatchRendererGroup を作れません。");
            }

            var owner = new GameObject("Plain BRG fixture test");
            var anchor = new GameObject("anchor");
            anchor.transform.SetParent(owner.transform, false);
            try
            {
                GameObject primitive = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Mesh mesh = primitive.GetComponent<MeshFilter>().sharedMesh;
                Material material = primitive.GetComponent<MeshRenderer>().sharedMaterial;
                Object.DestroyImmediate(primitive);
                var fixture = owner.AddComponent<PlainBrgLightingFixture>();
                fixture.SetItems(new[]
                {
                    new PlainBrgLightingFixture.Item
                    {
                        mesh = mesh, material = material, anchor = anchor.transform,
                        castShadows = true, receiveShadows = true
                    }
                });
                Assert.That(fixture.IsBuilt, Is.True);
                Assert.That(fixture.ItemCount, Is.EqualTo(1));
                fixture.ShadowCastersEnabled = false;
                Assert.That(fixture.ShadowCastersEnabled, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        private static ForwardLightingPathsVerification.Sample Sample(
            string mode, string lights, bool casters, float a, float b,
            float shadowedA = 0f, float shadowedB = 0f, bool drawn = true)
        {
            return new ForwardLightingPathsVerification.Sample
            {
                mode = mode,
                lights = lights,
                shadowCasters = casters,
                laneAMeanLuminance = a,
                laneBMeanLuminance = b,
                laneACoverage = 0.2f,
                laneBCoverage = drawn ? 0.2f : 0f,
                laneAShadowedFraction = shadowedA,
                laneBShadowedFraction = shadowedB,
                brgCameraCulls = drawn ? 1 : 0,
                brgLightCulls = 2
            };
        }

        private static string Verdict(
            ForwardLightingPathsVerification.Result result, string mode, string light, string kind)
        {
            return result.judgements
                .Single(j => j.mode == mode && j.light == light && j.kind == kind).verdict;
        }

        private static void Restore(SceneSetup[] setup)
        {
            if (setup.Length > 0)
            {
                EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
        }
    }
}
