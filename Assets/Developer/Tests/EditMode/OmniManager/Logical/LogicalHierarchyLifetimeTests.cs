using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Omni.Logical
{
    /// <summary>Domain Reloadを無効にした実Play往復で、階層通知の到達と重複を確認します。</summary>
    public sealed class LogicalHierarchyLifetimeTests
    {
        private readonly List<Object> m_OwnedObjects = new List<Object>();
        private bool m_SettingsCaptured;
        private bool m_PreviousOptionsEnabled;
        private EnterPlayModeOptions m_PreviousOptions;
        private SceneAsset m_PreviousStartScene;
        private RadialSceneBatchBackendMode m_PreviousBackendMode;

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            // UTFが通常Sceneを退避し、untitled bootstrapへ切り替えた後だけ実行します。
            // fixture自身は通常Sceneを閉じたり保存したりしません。
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
            Assert.That(SceneManager.GetActiveScene().path, Is.Empty,
                "UTFのuntitled bootstrap以外からPlayを開始してはいけません。");

            m_PreviousOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            m_PreviousOptions = EditorSettings.enterPlayModeOptions;
            m_PreviousStartScene = EditorSceneManager.playModeStartScene;
            m_PreviousBackendMode = RadialBatchRendererRegistry.Mode;
            m_SettingsCaptured = true;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // 一時Materialを製品BRG manifestへ渡さず、Globalの通常Renderer通知だけを検証します。
            RadialBatchRendererRegistry.Mode = RadialSceneBatchBackendMode.Legacy;
            EditorSceneManager.playModeStartScene = null;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            EditorSettings.enterPlayModeOptionsEnabled = true;
            AssertOwnedEmptyEntryScene();
        }

        /// <summary>実Playを2往復し、各同期変更で通知・世代・一覧・vetoが一度だけ更新されることを確認します。</summary>
        [UnityTest]
        public IEnumerator DomainReloadDisabled_TwoPlayRoundTrips_PreserveHierarchyInvalidation()
        {
            for (int round = 1; round <= 2; round++)
            {
                AssertOwnedEmptyEntryScene();
                // falseは「Domain Reloadを期待しない」の指定で、設定変更ではありません。
                // UTFはnested IEnumerator内のEnter/Exitを許可しないため本体で直接yieldします。
                yield return new EnterPlayMode(expectDomainReload: false);
                Assert.That(Application.isPlaying, Is.True);
                Assert.That(RadialBatchRendererRegistry.Mode,
                    Is.EqualTo(RadialSceneBatchBackendMode.Legacy));
                Assert.That(EditorSettings.enterPlayModeOptionsEnabled, Is.True);
                Assert.That(EditorSettings.enterPlayModeOptions,
                    Is.EqualTo(EnterPlayModeOptions.DisableDomainReload));
                Assert.That(SceneManager.GetActiveScene().path, Is.Empty);

                VerifyHierarchyMutations(round);
                RequestOwnedObjectDestruction();
                // Destroyの正規の完了境界だけを待ち、通知検証の途中ではyieldしません。
                yield return null;
                Assert.That(m_OwnedObjects.TrueForAll(item => item == null), Is.True,
                    "試験所有物を残したままEdit Modeへ戻してはいけません。");
                m_OwnedObjects.Clear();

                yield return new ExitPlayMode();
                Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
                AssertOwnedEmptyEntryScene();
                TestContext.WriteLine($"Domain Reload disabled round trip {round}: completed.");
            }
        }

        /// <summary>途中失敗時もPlayを終了し、開始Scene指定とEditor設定の元値を復元します。</summary>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (!m_SettingsCaptured)
            {
                yield break;
            }

            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    RequestOwnedObjectDestruction();
                    yield return null;
                    yield return new ExitPlayMode();
                }
            }
            finally
            {
                try
                {
                    if (!EditorApplication.isPlaying)
                    {
                        for (int index = m_OwnedObjects.Count - 1; index >= 0; index--)
                        {
                            if (m_OwnedObjects[index] != null)
                            {
                                Object.DestroyImmediate(m_OwnedObjects[index]);
                            }
                        }
                        m_OwnedObjects.Clear();
                        RadialGlobalRenderSystem.ClearAll();
                    }
                }
                finally
                {
                    if (m_SettingsCaptured)
                    {
                        EditorSettings.enterPlayModeOptions = m_PreviousOptions;
                        EditorSettings.enterPlayModeOptionsEnabled = m_PreviousOptionsEnabled;
                        EditorSceneManager.playModeStartScene = m_PreviousStartScene;
                        RadialBatchRendererRegistry.Mode = m_PreviousBackendMode;
                        m_SettingsCaptured = false;
                    }
                }
            }

            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False,
                "Play Modeからの復帰に失敗しました。");
            // 通常Sceneの復元はUTFのRestoreSceneSetupTaskがfixture終了後に行います。
        }

        private static void AssertOwnedEmptyEntryScene()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            Assert.That(EditorSceneManager.playModeStartScene, Is.Null);
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
            Scene scene = SceneManager.GetActiveScene();
            Assert.That(scene.path, Is.Empty);
            Assert.That(scene.GetRootGameObjects(), Is.Empty,
                "Playへ入る前の試験Sceneは空である必要があります。");
        }

        private void VerifyHierarchyMutations(int round)
        {
            GameObject control = CreateTarget($"LifetimeControl{round}", mixed: false);
            GameObject target = CreateTarget($"LifetimeMixedTarget{round}", mixed: true);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            var parent = new GameObject($"LifetimeLogicalParent{round}");
            m_OwnedObjects.Add(parent);
            target.transform.SetParent(parent.transform, false);

            // 生成直後のnative Rendererを収集してwarm状態を作るsetupです。
            // この後の検証対象の変更では、dirty通知・再収集・フレーム待機を挟みません。
            RadialGlobalRenderSystem.MarkDirty();
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.TryGetViewportVeto(out string reason), Is.True);
            Assert.That(reason, Does.Contain(target.name));

            AssertOneInvalidation(parent, () => parent.AddComponent<Omni.Logical.Transform>(),
                $"round {round}: add Logical ancestor");
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);

            AssertOneInvalidation(parent, () => parent.SetActive(false),
                $"round {round}: deactivate Logical ancestor");
            Assert.That(RadialGlobalRenderSystem.Targets, Has.No.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.Targets,
                Has.Member(control.GetComponent<MeshRenderer>()));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);

            AssertOneInvalidation(parent, () => parent.SetActive(true),
                $"round {round}: reactivate Logical ancestor");
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);
        }

        private static void AssertOneInvalidation(GameObject owner, Action mutation, string label)
        {
            int hierarchyNotifications = 0;
            int vetoInvalidations = 0;
            Action<Omni.Logical.Transform> hierarchyObserver = changed =>
            {
                if (changed != null && changed.gameObject == owner)
                {
                    hierarchyNotifications++;
                }
            };
            Action vetoObserver = () => vetoInvalidations++;
            OmniRenderCacheStamp before = OmniRenderCacheCoherency.Capture();
            Omni.Logical.Transform.RenderHierarchyChanged += hierarchyObserver;
            RadialGlobalRenderSystem.ViewportVetoInvalidated += vetoObserver;
            try
            {
                // observerは数えるだけにし、常駐UI購読者も解除しません。
                // 同期呼出し内の予期しない再入・二重購読は、件数を緩めず失敗として残します。
                mutation();
            }
            finally
            {
                RadialGlobalRenderSystem.ViewportVetoInvalidated -= vetoObserver;
                Omni.Logical.Transform.RenderHierarchyChanged -= hierarchyObserver;
            }

            OmniRenderCacheStamp after = OmniRenderCacheCoherency.Capture();
            Assert.That(hierarchyNotifications, Is.EqualTo(1), label);
            Assert.That(vetoInvalidations, Is.EqualTo(1), label);
            Assert.That(after.RendererCompatibility,
                Is.EqualTo(before.RendererCompatibility + 1UL), label);
            Assert.That(after.RendererState,
                Is.EqualTo(before.RendererState + 1UL), label);
            TestContext.WriteLine(
                $"{label}: hierarchy=1, veto=1, rendererCompatibility=" +
                $"{before.RendererCompatibility}->{after.RendererCompatibility}, " +
                $"rendererState={before.RendererState}->{after.RendererState}");
        }

        private GameObject CreateTarget(string name, bool mixed)
        {
            Shader radial = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(radial, Is.Not.Null);
            var radialMaterial = new Material(radial);
            m_OwnedObjects.Add(radialMaterial);
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            target.name = name;
            m_OwnedObjects.Add(target);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            if (mixed)
            {
                Shader plain = Shader.Find("Unlit/Color");
                Assert.That(plain, Is.Not.Null);
                var plainMaterial = new Material(plain);
                m_OwnedObjects.Add(plainMaterial);
                renderer.sharedMaterials = new[] { radialMaterial, plainMaterial };
            }
            else
            {
                renderer.sharedMaterial = radialMaterial;
            }
            return target;
        }

        private void RequestOwnedObjectDestruction()
        {
            for (int index = m_OwnedObjects.Count - 1; index >= 0; index--)
            {
                Object owned = m_OwnedObjects[index];
                if (owned == null)
                {
                    continue;
                }
                if (EditorApplication.isPlaying)
                {
                    Object.Destroy(owned);
                }
                else
                {
                    Object.DestroyImmediate(owned);
                }
            }
        }
    }
}
