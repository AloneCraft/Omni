using System.Collections.Generic;
using NUnit.Framework;
using Omni.Verification.Ecs;
using Omni.Verification.Vfx;
using Unity.Entities;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.VFX;
using Unity.Mathematics;

namespace Omni.Verification.Tests
{
    public sealed class RenderingRegressionSceneTests
    {
        [Test]
        public void IntegratedScenesAndSharedFixtureExist()
        {
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(
                Editor.RenderingRegressionSceneBuilder.RuntimeScene), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(
                Editor.RenderingRegressionSceneBuilder.EditorScene), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(
                Editor.RenderingRegressionSceneBuilder.PerformanceScene), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(
                Editor.RenderingRegressionSceneBuilder.FixturePrefab), Is.Not.Null);
        }

        [Test]
        public void SharedFixture_ContainsUsableTerrainSkinnedMeshAndParticleSystem()
        {
            GameObject fixture = AssetDatabase.LoadAssetAtPath<GameObject>(
                Editor.RenderingRegressionSceneBuilder.FixturePrefab);
            Terrain terrain = fixture.GetComponentInChildren<Terrain>(true);
            SkinnedMeshRenderer skinned = fixture.GetComponentInChildren<SkinnedMeshRenderer>(true);
            ParticleSystem particle = fixture.GetComponentInChildren<ParticleSystem>(true);

            Assert.That(terrain, Is.Not.Null);
            Assert.That(terrain.terrainData, Is.Not.Null);
            Assert.That(terrain.terrainData.size, Is.EqualTo(new Vector3(8f, 2f, 8f)));
            Assert.That(skinned, Is.Not.Null);
            Assert.That(skinned.enabled, Is.True);
            Assert.That(skinned.sharedMesh, Is.Not.Null);
            Assert.That(skinned.sharedMesh.bindposes, Has.Length.EqualTo(1));
            Assert.That(skinned.bones, Has.Length.EqualTo(1));
            Assert.That(particle, Is.Not.Null);
        }

        [Test]
        public void RuntimeScene_ConnectsUiEcsAndActualVfxAssets()
        {
            using var scope = new SceneScope(
                Editor.RenderingRegressionSceneBuilder.RuntimeScene);
            RenderingRegressionRuntimeController controller =
                FindInScene<RenderingRegressionRuntimeController>(scope.Scene);
            RenderingRegressionEcsBrgDriver driver =
                FindInScene<RenderingRegressionEcsBrgDriver>(scope.Scene);
            UIDocument document = FindInScene<UIDocument>(scope.Scene);
            VisualEffect[] effects = FindAllInScene<VisualEffect>(scope.Scene);
            RenderingRegressionEcsVfxBridge hybrid =
                FindInScene<RenderingRegressionEcsVfxBridge>(scope.Scene);

            Assert.That(controller, Is.Not.Null);
            Assert.That(document, Is.Not.Null);
            Assert.That(document.panelSettings, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.UsesEntitiesGraphics, Is.False);
            Assert.That(driver.GetComponent<Renderer>(), Is.Null);
            Assert.That(effects, Has.Length.EqualTo(5));
            Assert.That(hybrid, Is.Not.Null);
            Assert.That(hybrid.UsesEntitiesGraphics, Is.False);
            foreach (VisualEffect effect in effects)
            {
                Assert.That(effect.visualEffectAsset, Is.Not.Null, effect.name);
            }
        }

        [Test]
        public void VfxProfiles_RecordEntitiesGraphicsAsSeparateFollowUp()
        {
            string[] names =
            {
                "VFX_Quad", "VFX_Mesh", "VFX_Strip", "VFX_ShaderGraph", "VFX_LitDecal",
            };
            foreach (string name in names)
            {
                RenderingRegressionVfxProfile profile =
                    AssetDatabase.LoadAssetAtPath<RenderingRegressionVfxProfile>(
                        "Assets/OmniVerification/Generated/Profiles/" + name + ".asset");
                Assert.That(profile, Is.Not.Null, name);
                Assert.That(profile.visualEffectAsset, Is.Not.Null, profile.profileId);
                Assert.That(profile.outputKind, Is.Not.Empty, profile.profileId);
            }

            Assert.That(RenderingRegressionSupportPolicy.GetExecutionPathStatus(
                RenderingRegressionExecutionPath.EntitiesGraphics, out string reason),
                Is.EqualTo(RenderingRegressionStatus.Unsupported));
            Assert.That(reason, Does.Contain("RENDER-EG-001"));
        }

        [Test]
        public void VfxManifest_IsOwnedByVerificationAndDoesNotContaminateProductManifest()
        {
            const string verificationManifest =
                "Assets/OmniVerification/Generated/VFX/RadialVfxManifest.json";
            string verification = System.IO.File.ReadAllText(verificationManifest);
            Assert.That(verification, Does.Contain("\"schemaVersion\": 5"));
            Assert.That(verification, Does.Contain("Assets/OmniVerification/Generated/VFX/VFX_Quad.vfx"));

            const string productManifest = "Assets/Omni/Generated/VFX/RadialVfxManifest.json";
            if (System.IO.File.Exists(productManifest))
            {
                Assert.That(System.IO.File.ReadAllText(productManifest),
                    Does.Not.Contain("Assets/OmniVerification"));
            }
        }

        [Test]
        public void ExecutionPath_ActivatesOnlyItsOwnedFixtureRoot()
        {
            var controllerOwner = new GameObject("controller");
            var gameObjectRoot = new GameObject("game-object-root");
            var ecsRoot = new GameObject("ecs-root");
            var vfxRoot = new GameObject("vfx-root");
            try
            {
                RenderingRegressionRuntimeController controller =
                    controllerOwner.AddComponent<RenderingRegressionRuntimeController>();
                controller.ConfigureExecutionRoots(gameObjectRoot, ecsRoot, vfxRoot);

                AssertExecutionPath(controller,
                    RenderingRegressionExecutionPath.GameObjectMonoBehaviour,
                    gameObjectRoot, ecsRoot, vfxRoot, true, false, false,
                    RenderingRegressionRenderingPath.MeshRenderer);
                AssertExecutionPath(controller,
                    RenderingRegressionExecutionPath.EcsOmniBrg,
                    gameObjectRoot, ecsRoot, vfxRoot, false, true, false,
                    RenderingRegressionRenderingPath.OmniBrg);
                AssertExecutionPath(controller,
                    RenderingRegressionExecutionPath.VfxMonoBehaviour,
                    gameObjectRoot, ecsRoot, vfxRoot, false, false, true,
                    RenderingRegressionRenderingPath.VisualEffectGraph);
                AssertExecutionPath(controller,
                    RenderingRegressionExecutionPath.EcsVfxHybrid,
                    gameObjectRoot, ecsRoot, vfxRoot, false, false, true,
                    RenderingRegressionRenderingPath.VisualEffectGraph);
                AssertExecutionPath(controller,
                    RenderingRegressionExecutionPath.EntitiesGraphics,
                    gameObjectRoot, ecsRoot, vfxRoot, false, false, false,
                    RenderingRegressionRenderingPath.EntitiesGraphics);
            }
            finally
            {
                Object.DestroyImmediate(controllerOwner);
                Object.DestroyImmediate(gameObjectRoot);
                Object.DestroyImmediate(ecsRoot);
                Object.DestroyImmediate(vfxRoot);
            }
        }

        [Test]
        public void VfxEcsSystem_PreservesPreviousLogicalAnchorAndDeterministicClock()
        {
            using var world = new World("RenderingRegressionVfxEcsSystem test");
            RenderingRegressionVfxEcsSystem system =
                world.GetOrCreateSystemManaged<RenderingRegressionVfxEcsSystem>();
            EntityManager manager = world.EntityManager;
            Entity clockEntity = manager.CreateEntity(typeof(RenderingRegressionVfxEcsClock));
            Entity stateEntity = manager.CreateEntity(typeof(RenderingRegressionVfxEcsState));
            manager.SetComponentData(stateEntity, new RenderingRegressionVfxEcsState
            {
                CurrentAnchor = Omni.Logical.Position3.Zero,
                PreviousAnchor = Omni.Logical.Position3.Zero,
                Generation = 7,
            });

            manager.SetComponentData(clockEntity, new RenderingRegressionVfxEcsClock
            {
                TimeSeconds = 0.0,
                StepIndex = 0,
                Seed = 1234,
            });
            system.Update();
            RenderingRegressionVfxEcsState first =
                manager.GetComponentData<RenderingRegressionVfxEcsState>(stateEntity);
            Assert.That(first.CurrentAnchor.TryToFloat3(out float3 firstAnchor), Is.True);
            Assert.That(firstAnchor, Is.EqualTo(new float3(0f, 0f, 2f)));
            Assert.That(first.HistoryValid, Is.Zero);

            manager.SetComponentData(clockEntity, new RenderingRegressionVfxEcsClock
            {
                TimeSeconds = 1.0,
                StepIndex = 1,
                Seed = 1234,
            });
            system.Update();
            RenderingRegressionVfxEcsState second =
                manager.GetComponentData<RenderingRegressionVfxEcsState>(stateEntity);
            Assert.That(second.PreviousAnchor, Is.EqualTo(first.CurrentAnchor));
            Assert.That(second.CurrentAnchor.TryToFloat3(out float3 secondAnchor), Is.True);
            Assert.That(secondAnchor.x, Is.EqualTo(math.sin(1f) * 2f).Within(1e-6f));
            Assert.That(secondAnchor.y, Is.Zero);
            Assert.That(secondAnchor.z, Is.EqualTo(math.cos(1f) * 2f).Within(1e-6f));
            Assert.That(second.HistoryValid, Is.EqualTo(1));
            Assert.That(second.StepIndex, Is.EqualTo(1));
            Assert.That(second.Seed, Is.EqualTo(1234));
            Assert.That(second.Generation, Is.EqualTo(7));
        }

        [Test]
        public void MigratedD01_PreservesOriginalGuidAndRemovesLegacyPath()
        {
            Assert.That(AssetDatabase.AssetPathToGUID(
                Editor.RenderingRegressionSceneBuilder.RuntimeScene),
                Is.EqualTo("9c6e71f900efcce4caab014b5f5cee0a"));
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(
                "Assets/OmniVerification/Scenes/D01_HugeTriangleAndCrossing.unity"), Is.Null);
        }

        private static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T value = root.GetComponentInChildren<T>(true);
                if (value != null) return value;
            }
            return null;
        }

        private static void AssertExecutionPath(
            RenderingRegressionRuntimeController controller,
            RenderingRegressionExecutionPath executionPath,
            GameObject gameObjectRoot,
            GameObject ecsRoot,
            GameObject vfxRoot,
            bool expectGameObject,
            bool expectEcs,
            bool expectVfx,
            RenderingRegressionRenderingPath expectedRenderingPath)
        {
            controller.SelectExecutionPath(executionPath);
            Assert.That(controller.ExecutionPath, Is.EqualTo(executionPath));
            Assert.That(controller.RenderingPath, Is.EqualTo(expectedRenderingPath));
            Assert.That(gameObjectRoot.activeSelf, Is.EqualTo(expectGameObject));
            Assert.That(ecsRoot.activeSelf, Is.EqualTo(expectEcs));
            Assert.That(vfxRoot.activeSelf, Is.EqualTo(expectVfx));
        }

        private static T[] FindAllInScene<T>(Scene scene) where T : Component
        {
            var values = new List<T>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                values.AddRange(root.GetComponentsInChildren<T>(true));
            }
            return values.ToArray();
        }

        private sealed class SceneScope : System.IDisposable
        {
            public SceneScope(string path)
            {
                Scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            }

            public Scene Scene { get; }

            public void Dispose()
            {
                if (Scene.IsValid() && Scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(Scene, true);
                }
            }
        }
    }
}
