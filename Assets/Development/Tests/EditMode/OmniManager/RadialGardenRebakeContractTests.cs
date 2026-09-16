#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Omni.Bake;
using Omni.Core;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Garden再ベイクがScene/Binding/Registryを暗黙保存しない運用契約を固定します。
    /// </summary>
    public sealed class RadialGardenRebakeContractTests
    {
        private readonly List<Scene> m_TemporaryScenes = new List<Scene>();
        private readonly List<UnityEngine.Object> m_TransientObjects =
            new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            for (int index = m_TemporaryScenes.Count - 1; index >= 0; index--)
            {
                Scene scene = m_TemporaryScenes[index];
                if (scene.IsValid() && scene.isLoaded)
                {
                    EditorSceneManager.ClosePreviewScene(scene);
                }
            }

            m_TemporaryScenes.Clear();
            for (int index = m_TransientObjects.Count - 1; index >= 0; index--)
            {
                if (m_TransientObjects[index] != null)
                {
                    UnityEngine.Object.DestroyImmediate(m_TransientObjects[index]);
                }
            }

            m_TransientObjects.Clear();
        }

        [Test]
        public void DedicatedGardenRebakeEntry_IsPublicAndAutomationWired()
        {
            Assert.That(
                typeof(RadialBaker).GetMethod(
                    nameof(RadialBaker.RebakeGardenRadialData)),
                Is.Not.Null);

            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            string automation = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Development",
                "Tools",
                "Editor",
                "ProjectAutomation",
                "OmniOpenEditorAutomation.cs"));
            string invocationScript = File.ReadAllText(Path.Combine(
                projectRoot,
                "Tools",
                "Invoke-OmniOpenEditorCommand.ps1"));

            StringAssert.Contains(
                "\"rebake-garden-radial\" => RadialBaker.RebakeGardenRadialData()",
                automation);
            StringAssert.Contains(
                @"""open-garden-scene"" => OpenGardenSceneForVerification()",
                automation);
            StringAssert.Contains("'rebake-garden-radial'", invocationScript);
            StringAssert.Contains("'open-garden-scene'", invocationScript);
        }

        [Test]
        public void DedicatedGardenRebakeEntry_RequiresExistingBindingAndRegistryMapping()
        {
            string sourcePath = Path.Combine(
                Application.dataPath,
                "Omni",
                "Editor",
                "Manager",
                "RadialBaker.cs");
            string source = File.ReadAllText(sourcePath);
            int start = source.IndexOf(
                "public static string RebakeGardenRadialData()",
                StringComparison.Ordinal);
            int end = source.IndexOf(
                "public static int BakeAllLoadedScenes()",
                start,
                StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0));
            Assert.That(end, Is.GreaterThan(start));

            string methodSource = source.Substring(start, end - start);
            StringAssert.Contains("scene.isDirty", methodSource);
            StringAssert.Contains("TryValidateGardenRendererSet", methodSource);
            StringAssert.Contains("registry.TryGetData", methodSource);
            StringAssert.Contains("registeredData != existingData", methodSource);
            StringAssert.Contains("EditorSceneManager.CloseScene(scene, true)", methodSource);
            StringAssert.Contains("CollectSceneTargetsReadOnly", methodSource);
            StringAssert.Contains("TryBakeExistingGardenAssetOnly", methodSource);
            StringAssert.DoesNotContain("BakeScene(scene", methodSource);
            StringAssert.DoesNotContain("EnsureBinding", methodSource);
            StringAssert.DoesNotContain("SaveScene", methodSource);
        }

        [Test]
        public void CompatibleRendererSet_SameMembersInDifferentOrder_IsAccepted()
        {
            Scene scene = CreateTemporaryScene();
            Renderer first = CreateRenderer(scene, "First");
            Renderer second = CreateRenderer(scene, "Second");
            Omni.Rendering.Radial.BakeData data = CreateBakeData(2);
            RadialBakeBinding binding = CreateBinding(scene, data, first, second);

            bool compatible = RadialBaker.TryValidateGardenRendererSet(
                scene,
                binding,
                data,
                new[] { second, first },
                out string reason);

            Assert.That(compatible, Is.True, reason);
        }

        [Test]
        public void CompatibleRendererSet_NullOrDuplicateReference_FailsClosed()
        {
            Scene scene = CreateTemporaryScene();
            Renderer first = CreateRenderer(scene, "First");
            Renderer second = CreateRenderer(scene, "Second");
            Omni.Rendering.Radial.BakeData data = CreateBakeData(2);

            RadialBakeBinding nullBinding = CreateBinding(scene, data, first, null);
            Assert.That(
                RadialBaker.TryValidateGardenRendererSet(
                    scene,
                    nullBinding,
                    data,
                    new[] { first, second },
                    out _),
                Is.False);

            RadialBakeBinding duplicateBinding = CreateBinding(scene, data, first, first);
            Assert.That(
                RadialBaker.TryValidateGardenRendererSet(
                    scene,
                    duplicateBinding,
                    data,
                    new[] { first, second },
                    out _),
                Is.False);

            RadialBakeBinding validBinding = CreateBinding(scene, data, first, second);
            Assert.That(
                RadialBaker.TryValidateGardenRendererSet(
                    scene,
                    validBinding,
                    data,
                    new Renderer[] { first, null },
                    out _),
                Is.False);
            Assert.That(
                RadialBaker.TryValidateGardenRendererSet(
                    scene,
                    validBinding,
                    data,
                    new[] { first, first },
                    out _),
                Is.False);
        }

        [Test]
        public void CompatibleRendererSet_AddedMissingOrForeignSceneReference_FailsClosed()
        {
            Scene scene = CreateTemporaryScene();
            Scene foreignScene = CreateTemporaryScene();
            Renderer first = CreateRenderer(scene, "First");
            Renderer second = CreateRenderer(scene, "Second");
            Renderer added = CreateRenderer(scene, "Added");
            Renderer foreign = CreateRenderer(foreignScene, "Foreign");
            Omni.Rendering.Radial.BakeData data = CreateBakeData(2);
            RadialBakeBinding binding = CreateBinding(scene, data, first, second);

            Assert.That(
                RadialBaker.TryValidateGardenRendererSet(
                    scene,
                    binding,
                    data,
                    new[] { first },
                    out _),
                Is.False);
            Assert.That(
                RadialBaker.TryValidateGardenRendererSet(
                    scene,
                    binding,
                    data,
                    new[] { first, second, added },
                    out _),
                Is.False);
            Assert.That(
                RadialBaker.TryValidateGardenRendererSet(
                    scene,
                    binding,
                    data,
                    new[] { first, foreign },
                    out _),
                Is.False);

            RadialBakeBinding foreignBinding = CreateBinding(scene, data, first, foreign);
            Assert.That(
                RadialBaker.TryValidateGardenRendererSet(
                    scene,
                    foreignBinding,
                    data,
                    new[] { first, second },
                    out _),
                Is.False);
        }

        [Test]
        public void CompatibleRendererSet_DataAndEntryCountMustMatchBinding()
        {
            Scene scene = CreateTemporaryScene();
            Renderer first = CreateRenderer(scene, "First");
            Renderer second = CreateRenderer(scene, "Second");
            Omni.Rendering.Radial.BakeData data = CreateBakeData(2);
            Omni.Rendering.Radial.BakeData otherData = CreateBakeData(2);
            Omni.Rendering.Radial.BakeData wrongCountData = CreateBakeData(1);
            RadialBakeBinding binding = CreateBinding(scene, data, first, second);
            RadialBakeBinding wrongCountBinding =
                CreateBinding(scene, wrongCountData, first, second);

            Assert.That(
                RadialBaker.TryValidateGardenRendererSet(
                    scene,
                    binding,
                    otherData,
                    new[] { first, second },
                    out _),
                Is.False);
            Assert.That(
                RadialBaker.TryValidateGardenRendererSet(
                    scene,
                    wrongCountBinding,
                    wrongCountData,
                    new[] { first, second },
                    out _),
                Is.False);
        }

        [Test]
        public void StableRendererOrdering_UsesGlobalObjectIdAndNeverInstanceId()
        {
            string sourcePath = Path.Combine(
                Application.dataPath,
                "Omni",
                "Editor",
                "Manager",
                "RadialBaker.cs");
            string source = File.ReadAllText(sourcePath);

            StringAssert.Contains("GlobalObjectId.GetGlobalObjectIdSlow", source);
            StringAssert.DoesNotContain("GetInstanceID", source);
            StringAssert.Contains("CompareRenderersDeterministically", source);
        }

        [Test]
        public void GardenAssetOnlyPayload_UsesBindingEntryIdsAndSavesOnlyExistingData()
        {
            string sourcePath = Path.Combine(
                Application.dataPath,
                "Omni",
                "Editor",
                "Manager",
                "RadialBaker.cs");
            string source = File.ReadAllText(sourcePath);
            int start = source.IndexOf(
                "private static bool TryBakeExistingGardenAssetOnly",
                StringComparison.Ordinal);
            int end = source.IndexOf(
                "public static int BakeAllLoadedScenes()",
                start,
                StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0));
            Assert.That(end, Is.GreaterThan(start));

            string methodSource = source.Substring(start, end - start);
            StringAssert.Contains("binding.GetRenderer(entryId)", methodSource);
            StringAssert.Contains("BuildEntries(", methodSource);
            StringAssert.Contains("renderersInEntryIdOrder,", methodSource);
            StringAssert.Contains("RadialBakeSpatialIndexBuilder.Build(entries)", methodSource);
            StringAssert.Contains("existingData.SetData", methodSource);
            StringAssert.Contains("AssetDatabase.SaveAssetIfDirty(existingData)", methodSource);
            StringAssert.DoesNotContain("EnsureBinding", methodSource);
            StringAssert.DoesNotContain("LoadOrCreateBakeAsset", methodSource);
            StringAssert.DoesNotContain("RadialBakeRegistry", methodSource);
            StringAssert.DoesNotContain("MarkSceneDirty", methodSource);
            StringAssert.DoesNotContain("SaveScene", methodSource);
        }

        [Test]
        public void ReadOnlyGardenCollection_DoesNotRefreshRuntimeTargetsOrWriteBounds()
        {
            string sourcePath = Path.Combine(
                Application.dataPath,
                "Omni",
                "Editor",
                "Manager",
                "RadialBaker.cs");
            string source = File.ReadAllText(sourcePath);
            int start = source.IndexOf(
                "private static List<Renderer> CollectSceneTargetsReadOnly",
                StringComparison.Ordinal);
            int end = source.IndexOf(
                "private static bool UsesRadialShaderReadOnly",
                start,
                StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0));
            Assert.That(end, Is.GreaterThan(start));

            string methodSource = source.Substring(start, end - start);
            StringAssert.DoesNotContain("MarkDirty", methodSource);
            StringAssert.DoesNotContain("EnsureTargetsCollected", methodSource);
            StringAssert.DoesNotContain("RadialGlobalRenderSystem.Targets", methodSource);
            StringAssert.DoesNotContain("localBounds =", methodSource);
        }

        private Scene CreateTemporaryScene()
        {
            // Preview Sceneなら、ユーザーが未保存のuntitled Sceneを開いていても
            // 通常のScene構成を置換・保存せずにテスト対象を隔離できる。
            Scene scene = EditorSceneManager.NewPreviewScene();
            m_TemporaryScenes.Add(scene);
            return scene;
        }

        private static Renderer CreateRenderer(Scene scene, string name)
        {
            var gameObject = new GameObject(name);
            SceneManager.MoveGameObjectToScene(gameObject, scene);
            return gameObject.AddComponent<MeshRenderer>();
        }

        private static RadialBakeBinding CreateBinding(
            Scene scene,
            Omni.Rendering.Radial.BakeData data,
            params Renderer[] renderers)
        {
            var host = new GameObject("RadialBakeBinding");
            SceneManager.MoveGameObjectToScene(host, scene);
            RadialBakeBinding binding = host.AddComponent<RadialBakeBinding>();
            binding.SetData(data, renderers);
            return binding;
        }

        private Omni.Rendering.Radial.BakeData CreateBakeData(int entryCount)
        {
            Omni.Rendering.Radial.BakeData data = ScriptableObject.CreateInstance<Omni.Rendering.Radial.BakeData>();
            m_TransientObjects.Add(data);
            Assert.That(
                Omni.Logical.Aabb.TryCreate(
                    Omni.Logical.Position3.Zero,
                    Omni.Logical.Vector3.Zero,
                    out Omni.Logical.Aabb region),
                Is.True);
            data.SetData(
                "test-scene-guid",
                RadialSettings.Default,
                in region,
                false,
                "test-content",
                new Omni.Rendering.Radial.BakeEntry[entryCount],
                Array.Empty<Omni.Rendering.Radial.FarFieldGroup>());
            return data;
        }
    }
}
#endif
