using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Omni.Verification.Tests
{
    /// <summary>Functions単独Shader比較の参照保全・明示復元を確認します。GPU/OS操作の受入とは別です。</summary>
    public sealed class FunctionsSingleShaderComparisonSessionTests
    {
        private SceneSetup[] setup;
        private NewSceneSetup? bootstrap;
        private Scene scene;
        private FunctionsSingleShaderComparisonSession session;
        private GameObject witness;
        private string savedCopy;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            Assert.That(FunctionsSingleShaderComparisonSession.HasActiveSession, Is.False);
            Assert.That(FunctionsShaderComparisonSession.HasActiveSession, Is.False);
            foreach (Scene existing in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt))
                Assert.That(existing.isDirty, Is.False, "既存の未保存Sceneを閉じません: " + existing.path);
            setup = EditorSceneManager.GetSceneManagerSetup();
            if (!setup.Any(item => item.isActive && item.isLoaded && !string.IsNullOrEmpty(item.path)))
            {
                Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
                Scene initial = SceneManager.GetActiveScene();
                GameObject[] roots = initial.GetRootGameObjects();
                Assert.That(initial.path, Is.Empty);
                bool defaults = roots.Length == 2 && roots.Count(item => item.GetComponent<Camera>() != null) == 1 &&
                    roots.Count(item => item.GetComponent<Light>() != null) == 1 &&
                    roots.All(item => item.transform.childCount == 0 && item.GetComponents<Component>().All(component =>
                        component is Transform || component is Camera || component is AudioListener || component is Light ||
                        component.GetType().FullName == "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData" ||
                        component.GetType().FullName == "UnityEngine.Rendering.Universal.UniversalAdditionalLightData"));
                Assert.That(roots.Length == 0 || defaults, Is.True, "未知の未保存Sceneは破棄しません。");
                bootstrap = roots.Length == 0 ? NewSceneSetup.EmptyScene : NewSceneSetup.DefaultGameObjects;
            }
            scene = EditorSceneManager.OpenScene(DecalVerificationSceneBuilder.DemoScenePath, OpenSceneMode.Single);
            yield return null;
            Assert.That(EditorApplication.isCompiling || EditorApplication.isUpdating, Is.False);
            Assert.That(scene.isDirty, Is.False);
        }

        [TearDown]
        public void TearDown()
        {
            try { session?.Dispose(); }
            finally
            {
                session = null;
                if (witness != null) Object.DestroyImmediate(witness);
                if (bootstrap.HasValue) EditorSceneManager.NewScene(bootstrap.Value, NewSceneMode.Single);
                else if (setup != null) EditorSceneManager.RestoreSceneManagerSetup(setup);
                if (!string.IsNullOrEmpty(savedCopy)) AssetDatabase.DeleteAsset(savedCopy);
                bootstrap = null;
                savedCopy = null;
            }
        }

        private DecalProjector Projector => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<DecalProjector>(true))
            .Single(item => item.name == DecalVerificationSceneBuilder.ProjectorName);

        [Test]
        public void ProjectorOffOn_RestoresReferenceAndAssetBytesWithoutChangingShaderAsset()
        {
            DecalProjector projector = Projector;
            Material original = projector.material;
            string path = AssetDatabase.GetAssetPath(original);
            byte[] bytes = File.ReadAllBytes(path);
            byte[] meta = File.ReadAllBytes(path + ".meta");
            string originalJson = EditorJsonUtility.ToJson(original);
            var choices = FunctionsSingleShaderComparisonSession.GetAvailableShaders();
            Assert.That(choices.Single(item => item.Shader == original.shader).Supported, Is.True);
            session = new FunctionsSingleShaderComparisonSession(original.shader);
            Assert.That(projector.material, Is.EqualTo(original), "開始だけでは参照を変えません。");
            session.SetLogarithmic(false);
            Material clone = projector.material;
            Assert.That(clone, Is.Not.EqualTo(original));
            Assert.That(EditorUtility.IsPersistent(clone), Is.False);
            Assert.That(clone.shader, Is.Not.EqualTo(original.shader));
            Assert.That(clone.renderQueue, Is.EqualTo(original.renderQueue));
            session.SetLogarithmic(true);
            Assert.That(projector.material, Is.EqualTo(original));
            Assert.That(clone == null, Is.True);
            session.Dispose();
            Assert.That(EditorJsonUtility.ToJson(original), Is.EqualTo(originalJson));
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
            CollectionAssert.AreEqual(meta, File.ReadAllBytes(path + ".meta"));
        }

        [Test]
        public void ForeignSceneEditIsPreservedAndNeverClearedByRestore()
        {
            session = new FunctionsSingleShaderComparisonSession(Projector.material.shader);
            session.SetLogarithmic(false);
            witness = new GameObject("SingleShaderForeignEdit");
            SceneManager.MoveGameObjectToScene(witness, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            session.Dispose();
            Assert.That(witness != null, Is.True);
            Assert.That(scene.isDirty, Is.True);
        }

        [Test]
        public void ForeignProjectorReferenceIsNotOverwritten()
        {
            DecalProjector target = Projector;
            Material foreign = AssetDatabase.LoadAssetAtPath<Material>(DecalVerificationSceneBuilder.CheckerMaterialPath);
            session = new FunctionsSingleShaderComparisonSession(target.material.shader);
            session.SetLogarithmic(false);
            target.material = foreign;
            EditorSceneManager.MarkSceneDirty(scene);
            Assert.Throws<InvalidOperationException>(() => session.ValidateCurrentState());
            Assert.Throws<InvalidOperationException>(() => session.Dispose());
            Assert.That(target.material, Is.EqualTo(foreign));
            Assert.That(scene.isDirty, Is.True);
            Assert.That(session.IsActive, Is.False, "外部参照を残したままowned一時資産だけを片付けます。");
        }

        [Test]
        public void DisabledExistingMarkerIsRejectedBeforeAnySlotMutation()
        {
            MeshRenderer renderer = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MeshRenderer>())
                .First(item => item.sharedMaterial != null);
            Assert.That(renderer.GetComponent<RadialSceneBatchRendererExclusion>(), Is.Null);
            var marker = renderer.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
            marker.enabled = false;
            try
            {
                Material[] before = renderer.sharedMaterials;
                var choice = FunctionsSingleShaderComparisonSession.GetAvailableShaders().Single(item => item.Shader == before[0].shader);
                Assert.That(choice.Supported, Is.False);
                StringAssert.Contains("無効", choice.Reason);
                Assert.Throws<InvalidOperationException>(() => new FunctionsSingleShaderComparisonSession(before[0].shader));
                CollectionAssert.AreEqual(before, renderer.sharedMaterials);
                Assert.That(marker.enabled, Is.False);
            }
            finally { Object.DestroyImmediate(marker); }
        }

        [Test]
        public void UnknownSourceShaderIsRejectedAndOnlySelectedMultiSlotsAreCloned()
        {
            Material original = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Radial/Project/Omni/Verification/Generated/Materials/DecalSurfaceChecker_Source.mat");
            Material other = Projector.material;
            Assert.That(original, Is.Not.Null);
            Assert.That(FunctionsSingleShaderComparisonSession.TryResolveSourceShader(other, out _, out _), Is.True);
            Material unknown = new Material(Shader.Find("Hidden/InternalErrorShader"));
            try
            {
                Assert.That(FunctionsSingleShaderComparisonSession.TryResolveSourceShader(unknown, out _, out string reason), Is.False);
                Assert.That(reason, Is.Not.Empty);
            }
            finally { Object.DestroyImmediate(unknown); }
            witness = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(witness, scene);
            var renderer = witness.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { original, other, original };
            session = new FunctionsSingleShaderComparisonSession(original.shader);
            session.SetLogarithmic(false);
            var marker = renderer.GetComponent<RadialSceneBatchRendererExclusion>();
            Assert.That(marker, Is.Not.Null);
            Assert.That(marker.enabled, Is.True);
            Material[] off = renderer.sharedMaterials;
            Assert.That(off[0], Is.Not.EqualTo(original));
            Assert.That(off[1], Is.EqualTo(other), "他Shaderのslotは参照自体も変えません。");
            Assert.That(off[2], Is.Not.EqualTo(original));
            Assert.That(off[0].shader, Is.EqualTo(off[2].shader));
            session.Dispose();
            CollectionAssert.AreEqual(new[] { original, other, original }, renderer.sharedMaterials);
            Assert.That(marker == null, Is.True);
        }

        [Test]
        public void ExistingEnabledMarkerIsNeverOwnedOrDestroyed()
        {
            MeshRenderer renderer = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MeshRenderer>())
                .First(item => item.sharedMaterial != null);
            var existing = renderer.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
            try
            {
                session = new FunctionsSingleShaderComparisonSession(renderer.sharedMaterial.shader);
                session.SetLogarithmic(false);
                session.Dispose();
                Assert.That(existing != null && existing.enabled, Is.True);
                Assert.That(renderer.GetComponent<RadialSceneBatchRendererExclusion>(), Is.EqualTo(existing));
            }
            finally { Object.DestroyImmediate(existing); }
        }

        [Test]
        public void CommonAndSingleSessionsAreMutuallyExclusive()
        {
            using (var common = new FunctionsShaderComparisonSession())
                Assert.Throws<InvalidOperationException>(() => new FunctionsSingleShaderComparisonSession(Projector.material.shader));
            session = new FunctionsSingleShaderComparisonSession(Projector.material.shader);
            Assert.Throws<InvalidOperationException>(() => new FunctionsShaderComparisonSession());
            Assert.Throws<InvalidOperationException>(() => new FunctionsSingleShaderComparisonSession(Projector.material.shader));
        }

        [Test]
        public void FailedRestoreFiltersOnlyOwnedSceneSaveAndRetainsRecovery()
        {
            // save guardが壊れていても製品fixtureへ書かないよう、自分のcopyへ先に移ります。
            savedCopy = "Assets/Omni/Verification/Functions/SingleShaderFailureWitness_" + Guid.NewGuid().ToString("N") + ".unity";
            Assert.That(EditorSceneManager.SaveScene(scene, savedCopy, false), Is.True);
            DecalProjector target = Projector;
            Material original = target.material;
            session = new FunctionsSingleShaderComparisonSession(original.shader);
            session.SetLogarithmic(false);
            Material clone = target.material;
            witness = new GameObject("ForeignCloneReference");
            SceneManager.MoveGameObjectToScene(witness, scene);
            var foreign = witness.AddComponent<DecalProjector>();
            foreign.material = clone;
            byte[] before = File.ReadAllBytes(scene.path);
            string unrelated = "Assets/Unrelated.asset";
            string[] filtered = FunctionsSingleShaderComparisonSession.FilterSavePaths(new[] { scene.path, unrelated });
            CollectionAssert.AreEqual(new[] { unrelated }, filtered);
            Assert.That(session.IsActive, Is.True);
            Assert.That(clone != null, Is.True);
            EditorSceneManager.SaveScene(scene);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(scene.path), "未復元cloneを含むSceneを保存させません。");
            Assert.That(scene.isDirty, Is.True);
            foreign.material = null;
            Object.DestroyImmediate(witness);
            session.Dispose();
            Assert.That(target.material, Is.EqualTo(original));
            Assert.That(session.IsActive, Is.False);
        }

        [Test]
        public void ExplicitlyRegisteredOwnedWitnessIsRejectedWithoutRegistryMutation()
        {
            Material original = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Radial/Project/Omni/Verification/Generated/Materials/DecalSurfaceChecker_Source.mat");
            witness = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(witness, scene);
            var renderer = witness.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = original;
            var handle = RadialBatchRendererRegistry.Register(renderer);
            try
            {
                int registered = RadialBatchRendererRegistry.RegisteredRendererCount;
                var choice = FunctionsSingleShaderComparisonSession.GetAvailableShaders().Single(item => item.Shader == original.shader);
                Assert.That(choice.Supported, Is.False);
                StringAssert.Contains("明示登録", choice.Reason);
                Assert.Throws<InvalidOperationException>(() => new FunctionsSingleShaderComparisonSession(original.shader));
                Assert.That(RadialBatchRendererRegistry.RegisteredRendererCount, Is.EqualTo(registered));
                Assert.That(renderer.sharedMaterial, Is.EqualTo(original));
            }
            finally { RadialBatchRendererRegistry.Unregister(handle); }
        }

        [Test]
        public void SavingCopyRestoresBeforeSerializationAndDoesNotPersistClone()
        {
            DecalProjector target = Projector;
            Material original = target.material;
            session = new FunctionsSingleShaderComparisonSession(original.shader);
            session.SetLogarithmic(false);
            savedCopy = "Assets/Omni/Verification/Functions/SingleShaderSaveWitness_" + Guid.NewGuid().ToString("N") + ".unity";
            Assert.That(EditorSceneManager.SaveScene(scene, savedCopy, true), Is.True);
            Assert.That(session.IsActive, Is.False);
            Assert.That(target.material, Is.EqualTo(original));
            string text = File.ReadAllText(savedCopy);
            StringAssert.DoesNotContain("Omni single-shader OFF", text);
            StringAssert.Contains(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(original)), text);
        }

        [Test]
        public void SceneDropdownOpenCallbackPreservesSelectedDestinationAcrossRefresh()
        {
            Assert.That(scene.isDirty, Is.False, "Save dialogを出す状態では実行しません。");
            Assert.That(FunctionsSingleShaderComparisonSession.HasActiveSession, Is.False);
            Assert.That(FunctionsShaderComparisonSession.HasActiveSession, Is.False);
            // GetWindowはユーザー所有の既存窓を返すため使わず、テスト専用の非表示窓を所有します。
            var window = ScriptableObject.CreateInstance<FunctionsShaderComparisonWindow>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            try
            {
                typeof(FunctionsShaderComparisonWindow).GetMethod("CreateGUI", flags).Invoke(window, null);
                var dropdown = (DropdownField)typeof(FunctionsShaderComparisonWindow)
                    .GetField("sceneChoice", flags).GetValue(window);
                const string destination = "Assets/Omni/Verification/Functions/Decal.unity";
                Assert.That(SceneManager.GetActiveScene().path, Is.Not.EqualTo(destination));
                Assert.That(dropdown.choices, Does.Contain("Decal.unity"));
                dropdown.value = "Decal.unity";
                typeof(FunctionsShaderComparisonWindow).GetMethod("OpenSelectedScene", flags).Invoke(window, null);
                Assert.That(SceneManager.GetActiveScene().path, Is.EqualTo(destination),
                    "終了時Refreshで選択行先を現在Sceneへ置き換えてはいけません。API callback検証でありOSクリック試験ではありません。");
            }
            finally
            {
                // 非表示窓にはnative hostがないためClose()は呼ばず、所有窓のOnDisableを通します。
                if (window != null) Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void FailedWindowCloseReopensWithOwnedRecoveryAndCanFinishRestore()
        {
            DecalProjector target = Projector;
            Material original = target.material;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var first = ScriptableObject.CreateInstance<FunctionsShaderComparisonWindow>();
            FunctionsShaderComparisonWindow reopened = null;
            DecalProjector foreign = null;
            try
            {
                typeof(FunctionsShaderComparisonWindow).GetMethod("CreateGUI", flags).Invoke(first, null);
                var scope = (DropdownField)typeof(FunctionsShaderComparisonWindow).GetField("scopeChoice", flags).GetValue(first);
                scope.value = "選択Shaderのみ";
                // 非表示要素はPanelに接続されずChangeEventが届かないため、UIの表示更新境界を明示します。
                typeof(FunctionsShaderComparisonWindow).GetMethod("Refresh", flags).Invoke(first, null);
                var choice = (DropdownField)typeof(FunctionsShaderComparisonWindow).GetField("shaderChoice", flags).GetValue(first);
                choice.value = FunctionsSingleShaderComparisonSession.GetAvailableShaders()
                    .Single(item => item.Shader == original.shader).Label;
                typeof(FunctionsShaderComparisonWindow).GetMethod("StartComparison", flags).Invoke(first, null);
                session = (FunctionsSingleShaderComparisonSession)typeof(FunctionsShaderComparisonWindow)
                    .GetField("shaderSession", flags).GetValue(first);
                Assert.That(session, Is.Not.Null);
                session.SetLogarithmic(false);
                Material clone = target.material;
                witness = new GameObject("ForeignCloneReferenceAfterWindowClose");
                SceneManager.MoveGameObjectToScene(witness, scene);
                foreign = witness.AddComponent<DecalProjector>();
                foreign.material = clone;

                // ここはOnDisableの生命周期試験であり、OS操作による閉窓試験ではありません。
                if (first != null) Object.DestroyImmediate(first);
                Assert.That(session.IsActive, Is.True, "外部採用されたcloneを破棄せず回復情報を保持します。");
                Assert.That(clone != null, Is.True);
                reopened = ScriptableObject.CreateInstance<FunctionsShaderComparisonWindow>();
                typeof(FunctionsShaderComparisonWindow).GetMethod("CreateGUI", flags).Invoke(reopened, null);
                Assert.That(typeof(FunctionsShaderComparisonWindow).GetField("shaderSession", flags).GetValue(reopened),
                    Is.SameAs(session), "自分の閉窓で失敗したsessionだけを新しい窓へ引継ぎます。");
                var recoveredScope = (DropdownField)typeof(FunctionsShaderComparisonWindow).GetField("scopeChoice", flags).GetValue(reopened);
                Assert.That(recoveredScope.value, Is.EqualTo("選択Shaderのみ"));
                var stop = (Button)typeof(FunctionsShaderComparisonWindow).GetField("stop", flags).GetValue(reopened);
                Assert.That(stop.enabledSelf, Is.True, "回復を再試行する終了操作を失ってはいけません。");

                foreign.material = null;
                Object.DestroyImmediate(witness);
                witness = null;
                Assert.That((bool)typeof(FunctionsShaderComparisonWindow).GetMethod("TryEndComparison", flags).Invoke(reopened, null), Is.True);
                Assert.That(session.IsActive, Is.False);
                Assert.That(target.material, Is.EqualTo(original));
                Assert.That(clone == null, Is.True);
            }
            finally
            {
                // assertionが失敗した場合も所有する外部参照を先に解放し、sessionを取り残しません。
                if (foreign != null) foreign.material = null;
                if (witness != null) Object.DestroyImmediate(witness);
                witness = null;
                try { session?.Dispose(); }
                finally
                {
                    if (first != null) Object.DestroyImmediate(first);
                    if (reopened != null) Object.DestroyImmediate(reopened);
                }
            }
        }

        [Test]
        public void BeforePlayLifecycleHookRestoresWithoutEnteringPlayMode()
        {
            Material original = Projector.material;
            session = new FunctionsSingleShaderComparisonSession(original.shader);
            session.SetLogarithmic(false);
            session.RestoreForLifecycle();
            Assert.That(session.IsActive, Is.False);
            Assert.That(Projector.material, Is.EqualTo(original));
            Assert.That(EditorApplication.isPlaying, Is.False);
        }
    }
}
