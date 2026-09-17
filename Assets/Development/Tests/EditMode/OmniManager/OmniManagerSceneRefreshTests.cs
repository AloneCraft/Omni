using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni Managerを開いたままScene構成を変更したときの、安定待機とMaterial一覧更新の回帰です。
    /// </summary>
    public sealed class OmniManagerSceneRefreshTests
    {
        private const string BakedLitScene =
            "Assets/Omni/Verification/Functions/Shaders/Modules/01_BakedLit.unity";
        private const string TerrainBasemapScene =
            "Assets/Omni/Verification/Functions/Shaders/Modules/16_TerrainLitBasemapGen.unity";

        private SceneSetup[] m_PreviousSceneSetup;
        private OmniManagerWindow m_Window;

        [SetUp]
        public void SetUp()
        {
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(BakedLitScene));
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(TerrainBasemapScene));
            m_PreviousSceneSetup=EditorSceneManager.GetSceneManagerSetup();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if(m_Window!=null)
            {
                Object.DestroyImmediate(m_Window);
                m_Window=null;
            }

            if(m_PreviousSceneSetup!=null&&m_PreviousSceneSetup.Any(setup=>
                    !string.IsNullOrEmpty(setup.path)))
            {
                EditorSceneManager.RestoreSceneManagerSetup(m_PreviousSceneSetup);
            }
            else
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            }
            yield return null;
        }

        [Test]
        public void Scheduler_RequiresTwoStableEligibleEditorUpdates()
        {
            var state=new OmniManagerSceneRefreshState();
            int generation=state.Request();

            Assert.That(state.TryTakeReady("scene-a",true,out _),Is.False);
            Assert.That(state.TryTakeReady("scene-a",true,out int readyGeneration),Is.True);
            Assert.That(readyGeneration,Is.EqualTo(generation));
            Assert.That(state.TryTakeReady("scene-a",true,out _),Is.False);
            Assert.That(state.Finish(readyGeneration,true),Is.True);
            Assert.That(state.CompletedRefreshCount,Is.EqualTo(1));
        }

        [Test]
        public void Scheduler_NewRequestAndFingerprintChangeRestartStability()
        {
            var state=new OmniManagerSceneRefreshState();
            state.Request();
            Assert.That(state.TryTakeReady("scene-a",true,out _),Is.False);

            int newestGeneration=state.Request();
            Assert.That(state.TryTakeReady("scene-b",true,out _),Is.False);
            Assert.That(state.TryTakeReady("scene-c",true,out _),Is.False);
            Assert.That(state.TryTakeReady("scene-c",true,out int readyGeneration),Is.True);
            Assert.That(readyGeneration,Is.EqualTo(newestGeneration));
        }

        [Test]
        public void Scheduler_BlockedUpdatesAndCancelDoNotExecutePendingRequest()
        {
            var state=new OmniManagerSceneRefreshState();
            state.Request();

            Assert.That(state.TryTakeReady(string.Empty,false,out _),Is.False);
            Assert.That(state.TryTakeReady("scene-a",true,out _),Is.False,
                "コンパイル等で延期した更新は安定回数へ含めない");
            state.Cancel();
            Assert.That(state.IsPending,Is.False);
            Assert.That(state.TryTakeReady("scene-a",true,out _),Is.False);
        }

        [UnityTest]
        public IEnumerator SingleSceneSwitch_ReplacesMaterialsAfterStableUpdates()
        {
            EditorSceneManager.OpenScene(BakedLitScene,OpenSceneMode.Single);
            CreateManagerWindow();
            AssertSceneMaterialPresent("01_BakedLit");

            int refreshCount=m_Window.CompletedSceneRefreshCountForTesting;
            EditorSceneManager.OpenScene(TerrainBasemapScene,OpenSceneMode.Single);

            MaterialsTab materials=m_Window.MaterialsTabForTesting;
            Assert.That(materials.SceneRefreshPendingForTesting,Is.True);
            AssertSceneMaterialPresent("01_BakedLit");
            yield return WaitForSceneRefresh();

            Assert.That(m_Window.CompletedSceneRefreshCountForTesting-refreshCount,Is.EqualTo(1));
            AssertSceneMaterialPresent("16_TerrainLitBasemapGen");
            AssertSceneMaterialAbsent("01_BakedLit");
            Assert.That(materials.TargetSceneCountForTesting,Is.EqualTo(1));
            StringAssert.Contains("16_TerrainLitBasemapGen",materials.TargetScenesForTesting);
            Assert.That(materials.SceneRefreshPendingForTesting,Is.False);
        }

        [UnityTest]
        public IEnumerator AdditiveSceneOpenAndClose_AggregatesThenRemovesOnlyAddedMaterials()
        {
            EditorSceneManager.OpenScene(TerrainBasemapScene,OpenSceneMode.Single);
            CreateManagerWindow();
            AssertSceneMaterialPresent("16_TerrainLitBasemapGen");

            Scene baked=EditorSceneManager.OpenScene(BakedLitScene,OpenSceneMode.Additive);
            yield return WaitForSceneRefresh();
            AssertSceneMaterialPresent("16_TerrainLitBasemapGen");
            AssertSceneMaterialPresent("01_BakedLit");
            Assert.That(m_Window.MaterialsTabForTesting.TargetSceneCountForTesting,Is.EqualTo(2));

            EditorSceneManager.CloseScene(baked,true);
            yield return WaitForSceneRefresh();
            AssertSceneMaterialPresent("16_TerrainLitBasemapGen");
            AssertSceneMaterialAbsent("01_BakedLit");
            Assert.That(m_Window.MaterialsTabForTesting.TargetSceneCountForTesting,Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator SceneSwitch_PreservesFiltersAndClearsOnlyMissingSelection()
        {
            EditorSceneManager.OpenScene(BakedLitScene,OpenSceneMode.Single);
            CreateManagerWindow();
            MaterialsTab materials=m_Window.MaterialsTabForTesting;
            MaterialEntry selected=materials.MaterialEntriesForTesting.First(entry=>
                entry.SourcePath.Contains("01_BakedLit"));
            materials.SearchFilterForTesting="BakedLit";
            materials.DisplayFilterForTesting=1;
            materials.SelectedEntryForTesting=selected;

            EditorSceneManager.OpenScene(TerrainBasemapScene,OpenSceneMode.Single);
            Assert.That(materials.SceneRefreshPendingForTesting,Is.True);
            Assert.That(materials.SelectedEntryForTesting,Is.SameAs(selected));
            yield return WaitForSceneRefresh();

            Assert.That(materials.SearchFilterForTesting,Is.EqualTo("BakedLit"));
            Assert.That(materials.DisplayFilterForTesting,Is.EqualTo(1));
            Assert.That(materials.SelectedEntryForTesting,Is.Null);
        }

        [UnityTest]
        public IEnumerator DestroyedWindow_DiscardsPendingRefresh()
        {
            EditorSceneManager.OpenScene(BakedLitScene,OpenSceneMode.Single);
            CreateManagerWindow();
            EditorSceneManager.OpenScene(TerrainBasemapScene,OpenSceneMode.Single);
            Assert.That(m_Window.MaterialsTabForTesting.SceneRefreshPendingForTesting,Is.True);

            Object.DestroyImmediate(m_Window);
            m_Window=null;
            yield return null;
            yield return null;

            LogAssert.NoUnexpectedReceived();
        }

        private void CreateManagerWindow()
        {
            m_Window=ScriptableObject.CreateInstance<OmniManagerWindow>();
            Assert.That(m_Window.MaterialsTabForTesting,Is.Not.Null);
        }

        private IEnumerator WaitForSceneRefresh()
        {
            const int maximumUpdates=30;
            for(int update=0;update<maximumUpdates;update++)
            {
                if(m_Window!=null&&!m_Window.MaterialsTabForTesting.SceneRefreshPendingForTesting)
                {
                    yield break;
                }
                yield return null;
            }

            Assert.Fail($"Scene refresh did not finish within {maximumUpdates} Editor updates. " +
                $"Fingerprint: {OmniManagerWindow.BuildLoadedSceneFingerprint()}");
        }

        private void AssertSceneMaterialPresent(string marker)
        {
            Assert.That(m_Window.MaterialsTabForTesting.MaterialEntriesForTesting.Any(entry=>
                entry.SourcePath.Contains(marker)),Is.True,
                $"Expected a material containing '{marker}'.");
        }

        private void AssertSceneMaterialAbsent(string marker)
        {
            Assert.That(m_Window.MaterialsTabForTesting.MaterialEntriesForTesting.Any(entry=>
                entry.SourcePath.Contains(marker)),Is.False,
                $"Did not expect a material containing '{marker}'.");
        }
    }
}
