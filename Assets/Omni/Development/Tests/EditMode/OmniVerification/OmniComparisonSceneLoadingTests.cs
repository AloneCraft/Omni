using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Verification.Tests
{
    /// <summary>利用者向け比較のアセットを開く入口と、追加シーンの所有権を確認します。</summary>
    public sealed class OmniComparisonSceneLoadingTests
    {
        private const string Verification = "Assets/Omni/Core/Verification/";
        private const string Distance = Verification + "Examples/Distance_FarSurfaceSeparation.unity";
        private const string Cameras = Verification + "SharedScenes/3Cameras.unity";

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
                Assert.That(SceneManager.GetSceneByPath(manual).handle, Is.EqualTo(manualHandle));
            }
            finally
            {
                foreach (string path in new[] { alternate, extra, manual })
                {
                    Scene scene = SceneManager.GetSceneByPath(path);
                    if (scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
                }
                if (previous.Length != 0) EditorSceneManager.RestoreSceneManagerSetup(previous);
                foreach (string path in new[] { alternate, extra, manual })
                {
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null) AssetDatabase.DeleteAsset(path);
                }
            }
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
