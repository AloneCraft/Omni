using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Converter;
using Omni.Editor.BatchRendering;
using Omni.Editor.Diagnostics;
using Omni.Verification;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Playerへ埋め込むScene単位BRG Materialの境界を検証します。</summary>
    [TestFixture]
    public sealed class RadialBrgSceneMaterialCollectionTests
    {
        private readonly List<Material> m_Materials = new();
        private readonly List<Scene> m_Scenes = new();
        private readonly List<string> m_TemporaryScenePaths = new();
        private readonly List<string> m_TemporaryAssetFolders = new();
        private Scene m_PreviewScene;
        private System.Func<MeshRenderer, int, Material, bool> m_PreviousUnmappedSceneMaterial;
        private bool m_UnmappedSceneMaterialSaved;

        [SetUp]
        public void SetUp()
        {
            // Editorは「永続資産でないMaterialはsidecarを作れない」として、そのRendererをScene BRGの候補から外す判定を
            // 登録します（RadialSceneBrgUnmappedMaterialRegistration、9a63e998）。このFixtureはメモリ上のMaterialで
            // 収集の規則そのものを確かめるので、判定はテスト中だけ外します（RadialSceneBatchRendererServiceTestsと同じ扱い）。
            // 退避はSetUpの最初に行います。
            m_PreviousUnmappedSceneMaterial = ReadUnmappedSceneMaterialPredicate();
            m_UnmappedSceneMaterialSaved = true;
            RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial(null);
        }

        [TearDown]
        public void TearDown()
        {
            if (m_UnmappedSceneMaterialSaved)
            {
                RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial(
                    m_PreviousUnmappedSceneMaterial);
                m_PreviousUnmappedSceneMaterial = null;
                m_UnmappedSceneMaterialSaved = false;
            }

            if (m_PreviewScene.IsValid())
            {
                EditorSceneManager.ClosePreviewScene(m_PreviewScene);
                m_PreviewScene = default;
            }

            for (int index = m_Scenes.Count - 1; index >= 0; index--)
            {
                Scene scene = m_Scenes[index];
                if (scene.IsValid() && scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
            m_Scenes.Clear();

            foreach (string path in m_TemporaryScenePaths)
            {
                AssetDatabase.DeleteAsset(path);
            }
            m_TemporaryScenePaths.Clear();

            foreach (string folder in m_TemporaryAssetFolders)
            {
                AssetDatabase.DeleteAsset(folder);
            }
            m_TemporaryAssetFolders.Clear();

            foreach (Material material in m_Materials)
            {
                if (material != null)
                {
                    Object.DestroyImmediate(material);
                }
            }
            m_Materials.Clear();
        }

        /// <summary>他SceneのMaterialとDontSave階層を対象Sceneへ含めません。</summary>
        [Test]
        public void CollectSceneMaterials_ContainsOnlyEligibleObjectsInTargetScene()
        {
            Scene target = CreateScene();
            string temporaryPath = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/Developer/Tests/EditMode/OmniManager/__RadialBrgSceneMaterialCollectionTests.unity");
            m_TemporaryScenePaths.Add(temporaryPath);
            Assert.That(EditorSceneManager.SaveScene(target, temporaryPath), Is.True);
            Scene other = CreateScene();
            Material targetMaterial = CreateMaterial("Target");
            Material otherSceneMaterial = CreateMaterial("OtherScene");
            Material dontSaveMaterial = CreateMaterial("DontSave");

            CreateRenderer(target, targetMaterial, HideFlags.None);
            CreateRenderer(target, dontSaveMaterial, HideFlags.DontSaveInEditor);
            CreateRenderer(other, otherSceneMaterial, HideFlags.None);
            var inspectedMaterials = new HashSet<Material>();
            RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial((_, _, material) =>
            {
                inspectedMaterials.Add(material);
                return false;
            });

            HashSet<Material> result =
                RadialSceneBrgEditorIntegration.CollectSceneMaterialsForTests(target);

            Assert.That(result.Contains(targetMaterial), Is.True);
            Assert.That(result.Contains(otherSceneMaterial), Is.False);
            Assert.That(result.Contains(dontSaveMaterial), Is.False);
            Assert.That(inspectedMaterials.Contains(targetMaterial), Is.True);
            Assert.That(inspectedMaterials.Contains(dontSaveMaterial), Is.False);
        }

        /// <summary>RoomScreensのAnimator対象Rendererへ除外マーカーを保存します。</summary>
        [Test]
        public void RoomScreensPrefab_AnimatorRendererHasSceneBrgExclusion()
        {
            const string prefabPath =
                "Assets/Scenes/Terminal/Art/Props/Prefabs/RoomScreens_Prefab.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                RadialSceneBatchRendererExclusion[] exclusions =
                    root.GetComponentsInChildren<RadialSceneBatchRendererExclusion>(true);
                Assert.That(exclusions, Has.Length.EqualTo(1));
                GameObject screens = exclusions[0].gameObject;
                Assert.That(screens.GetComponent<MeshRenderer>(), Is.Not.Null);
                Assert.That(screens.GetComponent<Animator>(), Is.Not.Null);
                Assert.That(
                    screens.GetComponent("ScreenController"),
                    Is.Not.Null,
                    "Animatorと画面制御を持つScreensへマーカーを付ける必要があります。");

                var missing = new List<string>();
                foreach (MeshRenderer renderer in
                         root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!string.Equals(renderer.name, "Screens", System.StringComparison.Ordinal) ||
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>() != null)
                    {
                        continue;
                    }

                    UnityEngine.Object sourceObject =
                        PrefabUtility.GetCorrespondingObjectFromSource(renderer.gameObject);
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                        sourceObject, out string sourceGuid, out long sourceFileId);
                    missing.Add(
                        $"{GetHierarchyPath(renderer.transform)} " +
                        $"source={sourceGuid}:{sourceFileId}");
                }

                Assert.That(
                    missing,
                    Is.Empty,
                    "RoomScreens_Prefab内の全Screens Rendererに除外マーカーが必要です: " +
                    string.Join(" | ", missing));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        /// Animator が material property を書く ControlPanel Renderer は外部 MPB を持つため、
        /// Scene BRG resident にせず明示的に Native Radial 経路へ残します。
        /// </summary>
        [Test]
        public void ControlPanelPrefab_AnimatedMaterialRenderersAreExcluded()
        {
            const string prefabPath =
                "Assets/Scenes/Terminal/Art/Props/Prefabs/ControlPanel_Prefab.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var animatedPaths = new HashSet<string>();
                var missing = new List<string>();
                foreach (Animator animator in root.GetComponentsInChildren<Animator>(true))
                {
                    RuntimeAnimatorController controller = animator.runtimeAnimatorController;
                    Assert.That(controller, Is.Not.Null, GetHierarchyPath(animator.transform));
                    foreach (AnimationClip clip in controller.animationClips)
                    {
                        foreach (EditorCurveBinding binding in
                                 AnimationUtility.GetCurveBindings(clip))
                        {
                            if (binding.type != typeof(MeshRenderer) ||
                                !binding.propertyName.StartsWith(
                                    "material.", System.StringComparison.Ordinal))
                            {
                                continue;
                            }

                            Transform target = string.IsNullOrEmpty(binding.path)
                                ? animator.transform
                                : animator.transform.Find(binding.path);
                            string key = clip.name + ":" + binding.path + ":" +
                                binding.propertyName;
                            // 配布元 asset には現在の Prefab variant に存在しない旧 binding も
                            // 残っています。Unity が解決できない binding は MPB を作らないため、
                            // 実在する Renderer だけを BRG 所有権の対象にします。
                            if (target == null)
                            {
                                continue;
                            }
                            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
                            Assert.That(renderer, Is.Not.Null, key);
                            animatedPaths.Add(GetHierarchyPath(target));
                            if (renderer.GetComponent<RadialSceneBatchRendererExclusion>() == null)
                            {
                                missing.Add(GetHierarchyPath(target));
                            }
                        }
                    }
                }

                Assert.That(animatedPaths, Is.Not.Empty, prefabPath);
                Assert.That(
                    missing,
                    Is.Empty,
                    "material animation対象はScene BRG residentにできません: " +
                    string.Join(" | ", missing));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>OasisとTerminalのRoom2ScreensインスタンスへPrefabのマーカーを継承します。</summary>
        [TestCase("Assets/Scenes/Oasis/OasisScene.unity")]
        [TestCase("Assets/Scenes/Terminal/TerminalScene.unity")]
        public void RoomScreensSceneInstance_InheritsExclusion(string scenePath)
        {
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            bool openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            }

            try
            {
                var targets = new List<MeshRenderer>();
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (MeshRenderer renderer in
                             root.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (string.Equals(
                                renderer.name,
                                "Screens",
                                System.StringComparison.Ordinal) &&
                            HasAncestorNamed(renderer.transform, "Room2Screens") &&
                            renderer.GetComponent<Animator>() != null &&
                            renderer.GetComponent("ScreenController") != null)
                        {
                            targets.Add(renderer);
                        }
                    }
                }

                Assert.That(targets, Is.Not.Empty, scenePath);
                foreach (MeshRenderer renderer in targets)
                {
                    Assert.That(
                        renderer.GetComponent<RadialSceneBatchRendererExclusion>(),
                        Is.Not.Null,
                        GetHierarchyPath(renderer.transform));
                }
            }
            finally
            {
                if (openedForTest && scene.IsValid() && scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }
        /// <summary>除外マーカー付きRendererのMaterialはsidecar生成対象へ含めません。</summary>
        [Test]
        public void CollectSceneMaterials_ExclusionMarkerOmitsRendererMaterial()
        {
            Scene target = CreateScene();
            Material residentMaterial = CreateMaterial("Resident");
            Material excludedMaterial = CreateMaterial("Excluded");
            CreateRenderer(target, residentMaterial, HideFlags.None);
            MeshRenderer excluded =
                CreateRenderer(target, excludedMaterial, HideFlags.None);
            excluded.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
            LogAssert.Expect(
                LogType.Log,
                new Regex(
                    "^\\[Omni\\]\\[Scene BRG\\] BRG Scene Material Test is excluded by " +
                    nameof(RadialSceneBatchRendererExclusion) +
                    " and remains on the native Radial renderer path\\. " +
                    "rendererEntityId=[0-9]+, ownerEntityId=[0-9]+, " +
                    "backendGeneration=[0-9]+\\.$"));

            HashSet<Material> result =
                RadialSceneBrgEditorIntegration.CollectSceneMaterialsForTests(target);

            Assert.That(result.Contains(residentMaterial), Is.True);
            Assert.That(result.Contains(excludedMaterial), Is.False);
            Assert.That(excluded.forceRenderingOff, Is.False);
            LogAssert.NoUnexpectedReceived();
        }
        /// <summary>Preview SceneのRendererはPlayer用Manifestへ含めません。</summary>
        [Test]
        public void CollectSceneMaterials_PreviewSceneIsExcluded()
        {
            m_PreviewScene = EditorSceneManager.NewPreviewScene();
            Material previewMaterial = CreateMaterial("Preview");
            CreateRenderer(m_PreviewScene, previewMaterial, HideFlags.None);

            HashSet<Material> result =
                RadialSceneBrgEditorIntegration.CollectSceneMaterialsForTests(
                    m_PreviewScene);

            Assert.That(result, Is.Empty);
        }

        /// <summary>
        /// 外部所有として登録されたMaterialは製品用Scene BRG sidecarへ取り込まず、
        /// 登録がなければ通常のproject入力として取り込みます。
        /// Verification資産は通常のproject入力なので、所有者はテスト内だけで登録します。
        /// </summary>
        [Test]
        public void NormalizeMaterialSources_ExcludesExternallyOwnedMaterial()
        {
            const string sourcePath =
                "Assets/Developer/Verification/Core/Fixtures/Shaders/Materials/01_BakedLit_Source.mat";
            Material source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            Assert.That(source, Is.Not.Null, sourcePath);
            FieldInfo ownershipField = typeof(RadialMaterialConverter).GetField(
                "s_ExternalAssetOwnership", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(ownershipField, Is.Not.Null, "External ownership registry changed.");
            var previousOwnership = (System.Func<string, bool>)ownershipField.GetValue(null);
            try
            {
                {
                    // 外部所有として登録したMaterialは除外する
                    RadialMaterialConverter.RegisterExternalAssetOwnership(
                        path => path == sourcePath);
                    Assert.That(RadialMaterialConverter.IsExternallyOwnedAsset(sourcePath), Is.True);
                    Assert.That(
                        RadialSceneBrgEditorIntegration.TryNormalizeMaterialSourcesForTests(
                            new HashSet<Material> { source },
                            manifest: null,
                            out HashSet<Material> normalized,
                            out string reason),
                        Is.True,
                        reason);
                    Assert.That(normalized, Is.Empty);
                }
                {
                    // 所有者がいなければ通常のproject入力として取り込む
                    RadialMaterialConverter.RegisterExternalAssetOwnership(null);
                    Assert.That(RadialMaterialConverter.IsExternallyOwnedAsset(sourcePath), Is.False);
                    Assert.That(
                        RadialSceneBrgEditorIntegration.TryNormalizeMaterialSourcesForTests(
                            new HashSet<Material> { source },
                            manifest: null,
                            out HashSet<Material> normalized,
                            out string reason),
                        Is.True,
                        reason);
                    Assert.That(normalized, Is.EquivalentTo(new[] { source }));
                }
            }
            finally
            {
                RadialMaterialConverter.RegisterExternalAssetOwnership(previousOwnership);
            }
        }

        /// <summary>
        /// 実際のBakedLit比較Sceneを加算ロードしても、自動sidecar準備が失敗しないことを確認します。
        /// </summary>
        [Test]
        public void PrepareLoadedSceneSidecars_BakedLitVerificationScene_Succeeds()
        {
            const string scenePath =
                "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/01_BakedLit.unity";
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            m_Scenes.Add(scene);

            string result =
                RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();

            Assert.That(result, Does.StartWith("Loaded Scene BRG sidecars ready:"));
            foreach (Material source in
                     RadialSceneBrgEditorIntegration.CollectSceneMaterialsForTests(scene))
            {
                AssertSidecarContract(source);
            }
        }

        /// <summary>
        /// UsePassの参照先をBRG版へ差し替え、変換できない参照先では失敗します。
        /// </summary>
        [Test]
        public void TryRewriteUsePassTargets()
        {
            const string source =
                "SubShader {\n" +
                "    UsePass \"Omni/Radial/Test/Lit/ScenePickingPass\"\n" +
                "    UsePass \"Omni/Radial/Test/Lit/SceneSelectionPass\"\n" +
                "}\n";
            {
                //参照先Radial ShaderのGUID名のBRG Shaderへ差し替え、参照先名を1件にまとめるテスト
                bool rewritten = RadialSceneBrgEditorIntegration.TryRewriteUsePassTargets(
                    source,
                    name => ("0123456789abcdef0123456789abcdef", null),
                    out string result,
                    out List<string> targets,
                    out string reason);
                Assert.That(rewritten, Is.True, reason);
                StringAssert.Contains(
                    "UsePass \"Omni/Generated/BRG/0123456789abcdef0123456789abcdef/ScenePickingPass\"",
                    result);
                StringAssert.Contains(
                    "UsePass \"Omni/Generated/BRG/0123456789abcdef0123456789abcdef/SceneSelectionPass\"",
                    result);
                Assert.That(targets, Is.EqualTo(new[] { "Omni/Radial/Test/Lit" }));
            }
            {
                //変換できない参照先は元の非DOTS Passを残さず失敗させるテスト
                bool rewritten = RadialSceneBrgEditorIntegration.TryRewriteUsePassTargets(
                    source,
                    name => (null, "not convertible: " + name),
                    out string result,
                    out _,
                    out string reason);
                Assert.That(rewritten, Is.False);
                StringAssert.Contains("not convertible: Omni/Radial/Test/Lit", reason);
                Assert.That(result, Is.EqualTo(source));
            }
        }

        /// <summary>
        /// Hash確定は今回作り直したentryだけを対象にし、他Sceneのentryは解決できなくても
        /// 変更しません。古いsidecarへ最新Hashを付けて陳腐化を隠さないためです。
        /// </summary>
        [Test]
        public void RecomputeDependencyHashes_OnlyFinalizesRegeneratedEntries()
        {
            Material unrelatedSource = CreateMaterial("UnrelatedSource");
            Material unrelatedSidecar = CreateMaterial("UnrelatedSidecar");
            var manifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
            try
            {
                manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry>
                {
                    CreateEntry(unrelatedSource, unrelatedSidecar, "stale-hash")
                });
                {
                    //作り直していないentryは解決できなくても成功し、Hashと内容を保つテスト
                    bool finalized = RadialSceneBrgEditorIntegration
                        .TryRecomputeDependencyHashesForTests(
                            manifest, new HashSet<Material>(), out _, out string reason);
                    Assert.That(finalized, Is.True, reason);
                    Assert.That(manifest.Entries.Count, Is.EqualTo(1));
                    Assert.That(manifest.Entries[0].DependencyHash, Is.EqualTo("stale-hash"));
                    Assert.That(manifest.Entries[0].SidecarMaterial, Is.SameAs(unrelatedSidecar));
                }
                {
                    //作り直したentryを解決できなければ、失敗元の元Materialを返すテスト
                    bool finalized = RadialSceneBrgEditorIntegration
                        .TryRecomputeDependencyHashesForTests(
                            manifest,
                            new HashSet<Material> { unrelatedSource },
                            out Material failedSource,
                            out _);
                    Assert.That(finalized, Is.False);
                    Assert.That(failedSource, Is.SameAs(unrelatedSource));
                    Assert.That(manifest.Entries[0].DependencyHash, Is.EqualTo("stale-hash"));
                }
            }
            finally
            {
                Object.DestroyImmediate(manifest);
            }
        }

        /// <summary>ビルド対象の変換済みMaterialだけをBRGの依存Hash確定より前に保存します。</summary>
        [Test]
        public void CommitDirtyBuildMaterialSources_PersistsOnlyReferencedConvertedAsset()
        {
            string folder = AssetDatabase.GenerateUniqueAssetPath("Assets/__OmniBrgBuildSourceTest");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            m_TemporaryAssetFolders.Add(folder);

            Material target = CreateMaterial("Target");
            Material otherScene = CreateMaterial("OtherScene");
            Material unconverted = CreateMaterial("Unconverted");
            Material rendered = CreateMaterial("Rendered");
            Shader radialLit = RadialTestShaders.Load("Shaders/Lit.shader");
            target.shader = radialLit;
            otherScene.shader = radialLit;
            rendered.shader = radialLit;
            string targetPath = folder + "/Target.mat";
            string otherPath = folder + "/OtherScene.mat";
            string unconvertedPath = folder + "/Unconverted.mat";
            string renderedPath = folder + "/Rendered.mat";
            AssetDatabase.CreateAsset(target, targetPath);
            AssetDatabase.CreateAsset(otherScene, otherPath);
            AssetDatabase.CreateAsset(unconverted, unconvertedPath);
            AssetDatabase.CreateAsset(rendered, renderedPath);

            string buildPath = folder + "/Build.unity";
            Scene build = CreateScene();
            // 名前の無いSceneが開いていると、次のSceneを足せません。
            Assert.That(EditorSceneManager.SaveScene(build, buildPath), Is.True);
            Scene outside = CreateScene();
            CreateRenderer(build, target, HideFlags.None);
            CreateRenderer(build, unconverted, HideFlags.None);
            CreateRenderer(build, rendered, HideFlags.None);
            CreateRenderer(outside, otherScene, HideFlags.None);
            Assert.That(EditorSceneManager.SaveScene(build, buildPath), Is.True);
            Assert.That(EditorSceneManager.SaveScene(outside, folder + "/Outside.unity"), Is.True);
            Hash128 previousHash = AssetDatabase.GetAssetDependencyHash(targetPath);
            byte[] outsideBytes = File.ReadAllBytes(otherPath);
            byte[] unconvertedBytes = File.ReadAllBytes(unconvertedPath);
            byte[] renderedBytes = File.ReadAllBytes(renderedPath);

            var store = ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            var manifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
            try
            {
                OmniMaterialShaderSwitchService.SetStoreForTests(store);
                manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry>
                {
                    CreateEntry(target, null, "old"),
                    CreateEntry(otherScene, null, "unchanged-outside"),
                    CreateEntry(unconverted, null, "unchanged-unconverted"),
                    CreateEntry(rendered, null, "unchanged-rendered"),
                });
                // 描画のたびにURPが行う見直しです。ファイルに残す変更ではありません。
                OmniMaterialShaderField.Revalidate(rendered);
                EditorUtility.SetDirty(rendered);
                foreach (Material source in new[] { target, otherScene, unconverted })
                {
                    source.renderQueue = 1950;
                    EditorUtility.SetDirty(source);
                }

                HashSet<Material> committed = RadialSceneBrgEditorIntegration
                    .CommitDirtyBuildMaterialSources(manifest, new[] { buildPath });

                Assert.That(committed, Is.EquivalentTo(new[] { target }));
                Assert.That(AssetDatabase.GetAssetDependencyHash(targetPath), Is.Not.EqualTo(previousHash));
                Assert.That(AssetDatabase.LoadAssetAtPath<Material>(targetPath).rawRenderQueue, Is.EqualTo(1950));
                Assert.That(EditorUtility.IsDirty(target), Is.False);
                Assert.That(EditorUtility.IsDirty(otherScene), Is.True);
                Assert.That(EditorUtility.IsDirty(unconverted), Is.True);
                Assert.That(File.ReadAllBytes(otherPath), Is.EqualTo(outsideBytes));
                Assert.That(File.ReadAllBytes(unconvertedPath), Is.EqualTo(unconvertedBytes));
                Assert.That(File.ReadAllBytes(renderedPath), Is.EqualTo(renderedBytes));
            }
            finally
            {
                OmniMaterialShaderSwitchService.SetStoreForTests(null);
                Object.DestroyImmediate(store);
                Object.DestroyImmediate(manifest);
            }
        }

        /// <summary>ロードScene向け差分更新は他Sceneの既存entryを保持します。</summary>
        [Test]
        public void MergeIncrementalEntries_PreservesUnrelatedAndReplacesRequiredSource()
        {
            Material sourceA = CreateMaterial("Source A");
            Material sourceB = CreateMaterial("Source B");
            Material oldSidecarA = CreateMaterial("Old Sidecar A");
            Material newSidecarA = CreateMaterial("New Sidecar A");
            Material sidecarB = CreateMaterial("Sidecar B");
            RadialBrgMaterialManifestEntry oldA =
                CreateEntry(sourceA, oldSidecarA, "old");
            RadialBrgMaterialManifestEntry replacementA =
                CreateEntry(sourceA, newSidecarA, "new");
            RadialBrgMaterialManifestEntry existingB =
                CreateEntry(sourceB, sidecarB, "stable");

            List<RadialBrgMaterialManifestEntry> result =
                RadialSceneBrgEditorIntegration.MergeIncrementalEntriesForTests(
                    new[] { oldA, existingB },
                    new[] { replacementA });

            Assert.That(result, Has.Count.EqualTo(2));
            Assert.That(result, Does.Contain(replacementA));
            Assert.That(result, Does.Contain(existingB));
            Assert.That(result.Contains(oldA), Is.False);
        }

        /// <summary>期待Shader、依存Hash、GPU Instancing、DOTS keywordをすべて要求します。</summary>
        [Test]
        public void IsEntryCurrent_RequiresExpectedShaderHashInstancingAndDotsKeyword()
        {
            Material source = CreateMaterial("Source");
            Material sidecar = CreateMaterial("Sidecar");
            Shader radialShader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Developer/Verification/Core/Shaders/RadialStencilOnly.shader");
            EnsureStencilBrgShaderGenerated();
            Shader expectedShader = RadialSceneBrgEditorIntegration
                .GetExpectedBrgShaderForTests(radialShader);
            Assert.That(expectedShader, Is.Not.Null);
            sidecar.shader = expectedShader;
            sidecar.enableInstancing = true;
            sidecar.EnableKeyword("DOTS_INSTANCING_ON");
            RadialBrgMaterialManifestEntry entry =
                CreateEntry(source, sidecar, "expected");

            Assert.That(
                RadialSceneBrgEditorIntegration.IsEntryCurrentForTests(
                    entry, source, expectedShader, "expected"),
                Is.True);
            Assert.That(
                RadialSceneBrgEditorIntegration.IsEntryCurrentForTests(
                    entry, source, expectedShader, "changed"),
                Is.False);
            sidecar.enableInstancing = false;
            Assert.That(
                RadialSceneBrgEditorIntegration.IsEntryCurrentForTests(
                    entry, source, expectedShader, "expected"),
                Is.False);
            sidecar.enableInstancing = true;
            sidecar.DisableKeyword("DOTS_INSTANCING_ON");
            Assert.That(
                RadialSceneBrgEditorIntegration.IsEntryCurrentForTests(
                    entry, source, expectedShader, "expected"),
                Is.False);
            sidecar.EnableKeyword("DOTS_INSTANCING_ON");
            Shader unexpectedShader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(unexpectedShader, Is.Not.Null);
            Assert.That(unexpectedShader, Is.Not.EqualTo(expectedShader));
            Assert.That(
                RadialSceneBrgEditorIntegration.IsEntryCurrentForTests(
                    entry, source, unexpectedShader, "expected"),
                Is.False);
        }

        /// <summary>
        /// 元Materialの custom render queue と違う sidecar は古いと判定します（Shader設定で既定へ戻った
        /// sidecar が透明物体の描画順を失ったまま使われ続けないように）。
        /// </summary>
        [Test]
        public void IsEntryCurrent_RequiresMatchingCustomRenderQueue()
        {
            Material source = CreateMaterial("Queue Source");
            Material sidecar = CreateMaterial("Queue Sidecar");
            Shader radialShader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Developer/Verification/Core/Shaders/RadialStencilOnly.shader");
            EnsureStencilBrgShaderGenerated();
            Shader expectedShader = RadialSceneBrgEditorIntegration
                .GetExpectedBrgShaderForTests(radialShader);
            Assert.That(expectedShader, Is.Not.Null);
            sidecar.shader = expectedShader;
            sidecar.enableInstancing = true;
            sidecar.EnableKeyword("DOTS_INSTANCING_ON");
            source.renderQueue = 3012;
            RadialBrgMaterialManifestEntry entry =
                CreateEntry(source, sidecar, "expected");

            Assert.That(
                RadialSceneBrgEditorIntegration.IsEntryCurrentForTests(
                    entry, source, expectedShader, "expected"),
                Is.False);
            sidecar.renderQueue = 3012;
            Assert.That(
                RadialSceneBrgEditorIntegration.IsEntryCurrentForTests(
                    entry, source, expectedShader, "expected"),
                Is.True);
        }

        /// <summary>StencilOnlyの旧Shader参照はHash一致でも鮮度判定を通過しません。</summary>
        [Test]
        public void IsEntryCurrent_StencilOnlyOriginalShaderReference_IsStale()
        {
            const string radialShaderPath =
                "Assets/Developer/Verification/Core/Shaders/RadialStencilOnly.shader";
            Shader radialShader = AssetDatabase.LoadAssetAtPath<Shader>(radialShaderPath);
            Assert.That(radialShader, Is.Not.Null, radialShaderPath);
            EnsureStencilBrgShaderGenerated();
            Shader expectedShader = RadialSceneBrgEditorIntegration
                .GetExpectedBrgShaderForTests(radialShader);
            Assert.That(expectedShader, Is.Not.Null);
            Assert.That(
                AssetDatabase.GetAssetPath(expectedShader),
                Is.EqualTo(
                    "Assets/Radial/BRG/Shaders/" +
                    AssetDatabase.AssetPathToGUID(radialShaderPath) +
                    "_BRG.shader"));

            Material source = CreateMaterial("Stencil Source");
            Material staleSidecar = CreateMaterial("Stale Stencil Sidecar");
            Shader originalShader = Shader.Find("Custom/StencilOnly");
            Assert.That(originalShader, Is.Not.Null);
            staleSidecar.shader = originalShader;
            staleSidecar.enableInstancing = true;
            staleSidecar.EnableKeyword("DOTS_INSTANCING_ON");
            RadialBrgMaterialManifestEntry entry =
                CreateEntry(source, staleSidecar, "matching-hash");

            Assert.That(
                RadialSceneBrgEditorIntegration.IsEntryCurrentForTests(
                    entry, source, expectedShader, "matching-hash"),
                Is.False);
        }

        /// <summary>
        /// 元のURP MaterialをそのままBRG化するとGPU pickingだけ命中し、Forward描画は
        /// Radial座標へ移動しません。BRG Shaderは必ず生成済みのRadial Shader（切替やManagerが作るRadial Materialと
        /// 同じShader）から解決します。Radial Materialの写しには依りません（写しの有無は
        /// <c>RadialSceneBrgStandardBaseTests</c>）。
        /// </summary>
        [Test]
        public void ResolveBrgShader_GalaxySourceUsesGeneratedRadialShader()
        {
            const string sourcePath =
                DevelopmentVerificationPaths.Shared + "/Materials/GalaxyMoon.mat";
            Material source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            Assert.That(source, Is.Not.Null, sourcePath);

            // 生成した対数Materialは追跡しない生成物で、古い生成物は失われたShaderを指し得ます。切替の準備と同じ生成で用意します。
            Assert.That(
                RadialMaterialPreparationService.TryEnsure(
                    source, false, out Material radial, out _, out string prepareReason),
                Is.True, prepareReason);
            string radialPath = AssetDatabase.GetAssetPath(radial);
            Assert.That(radial, Is.Not.Null, radialPath);
            Assert.That(radial.shader, Is.Not.Null, radialPath);
            Assert.That(radialPath, Is.EqualTo(RadialMaterialConverter.GetOmniOutputPath(sourcePath)));

            Assert.That(
                RadialSceneBrgEditorIntegration.TryResolveBrgShaderForTests(
                    source,
                    out Shader resolved,
                    out string reason),
                Is.True,
                reason);
            Assert.That(resolved, Is.SameAs(radial.shader));
            Assert.That(resolved, Is.Not.SameAs(source.shader));
            string resolvedPath = AssetDatabase.GetAssetPath(resolved);
            Assert.That(
                resolvedPath,
                Is.EqualTo(RadialTestShaders.Path("Shaders/Lit.shader")),
                resolvedPath);
        }

        /// <summary>
        /// BRG sidecarからMaterial propertyだけを外し、DOTS metadata宣言は維持します。
        /// これにより独自CBUFFERがMaterial propertyを所有してSRP Batcher非互換になる回帰を防ぎます。
        /// </summary>
        [Test]
        public void StripBrgRadialProperties_PreservesDotsDeclarations()
        {
            char quote = (char)34;
            string source =
                "Shader " + quote + "Tests/BRG" + quote + "\n{\nProperties\n{\n" +
                "  _BaseColor(" + quote + "Color" + quote + ", Color) = (1,1,1,1)\n" +
                "  _RadialGlobal_RadialScale(" + quote + "Scale" + quote + ", Float) = 1\n" +
                "}\nHLSLPROGRAM\n" +
                "UNITY_DOTS_INSTANCED_PROP(float, _RadialGlobal_RadialScale)\n" +
                "ENDHLSL\n}";

            string result =
                RadialSceneBrgEditorIntegration
                    .StripBrgOnlyRadialMaterialPropertiesForTests(source);

            StringAssert.Contains("_BaseColor", result);
            StringAssert.DoesNotContain(
                "_RadialGlobal_RadialScale(" + quote + "Scale" + quote,
                result);
            StringAssert.Contains(
                "UNITY_DOTS_INSTANCED_PROP(float, _RadialGlobal_RadialScale)",
                result);
        }

        /// <summary>
        /// BRG専用sidecarの各programをDOTS単一経路へ固定します。
        /// </summary>
        [Test]
        public void PrepareBrgShader_RequiresDotsPathInEveryProgram()
        {
            const string optional = "#pragma multi_compile _ DOTS_INSTANCING_ON";
            const string required = "#pragma multi_compile DOTS_INSTANCING_ON";
            const string sync = "#pragma editor_sync_compilation";
            const string include =
                "#include_with_pragmas \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl\"";
            const string motionInclude =
                "#include_with_pragmas \"Assets/Omni/Core/Runtime/Sharders/RadialObjectMotionVectors.hlsl\"";
            string source =
                "HLSLPROGRAM\n" + optional + "\n#pragma multi_compile_instancing\n" +
                include + "\n" + motionInclude + "\nENDHLSL\n" +
                "HLSLPROGRAM\nENDHLSL";

            string result = RadialSceneBrgEditorIntegration
                .PrepareBrgShaderProgramsForTests(source);

            StringAssert.DoesNotContain(include, result);
            Assert.That(
                CountOccurrences(result, "#define OMNI_BRG_SIDECAR 1"),
                Is.EqualTo(2));
            Assert.That(
                CountOccurrences(result, required),
                Is.EqualTo(2));
            Assert.That(
                CountOccurrences(result, sync),
                Is.EqualTo(2));
            StringAssert.DoesNotContain(optional, result);
            StringAssert.DoesNotContain("#pragma multi_compile_instancing", result);
            StringAssert.DoesNotContain(motionInclude, result);
            const string plainMotionInclude =
                "#include \"Assets/Omni/Core/Runtime/Sharders/RadialObjectMotionVectors.hlsl\"";
            StringAssert.Contains(plainMotionInclude, result);
            StringAssert.DoesNotContain("#define DOTS_INSTANCING_ON 1", result);

            // 通常includeで失うentryとkeywordのpragmaはPassへ明示し、prologueと衝突する
            // targetは持ち込みません（RENDER-BRG-MV-001）。
            int motionIncludeIndex = result.IndexOf(plainMotionInclude, System.StringComparison.Ordinal);
            foreach (string pragma in new[]
                     {
                         "#pragma vertex vert",
                         "#pragma fragment frag",
                         "#include_with_pragmas \"Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl\""
                     })
            {
                int index = result.IndexOf(pragma, System.StringComparison.Ordinal);
                Assert.That(index, Is.GreaterThanOrEqualTo(0), pragma);
                Assert.That(index, Is.LessThan(motionIncludeIndex), pragma);
            }
            StringAssert.DoesNotContain("#pragma target 3.5", result);
        }

        /// <summary>
        /// MotionVectors includeを読めない場合は、entry pragmaの無いPassを作らず変換を失敗させます。
        /// </summary>
        [Test]
        public void PrepareBrgShader_UnreadableMotionVectorIncludeFails()
        {
            const string source =
                "HLSLPROGRAM\n" +
                "#include_with_pragmas \"Assets/Missing/RadialObjectMotionVectors.hlsl\"\n" +
                "ENDHLSL";

            BuildFailedException exception = Assert.Throws<BuildFailedException>(() =>
                RadialSceneBrgEditorIntegration.PrepareBrgShaderProgramsForTests(
                    source, null, path => null));

            StringAssert.Contains("MotionVectors include could not be read", exception.Message);
        }

        /// <summary>StencilOnlyのForward・Picking・SceneSelectionをすべてDOTS専用化します。</summary>
        [Test]
        public void PrepareBrgShader_StencilOnlyRequiresDotsPathInEveryProgram()
        {
            const string sourcePath =
                "Assets/Developer/Verification/Core/Shaders/RadialStencilOnly.shader";
            string source = File.ReadAllText(sourcePath);
            string result = RadialSceneBrgEditorIntegration
                .PrepareBrgShaderProgramsForTests(source);
            int programCount = CountOccurrences(result, "HLSLPROGRAM");

            Assert.That(programCount, Is.EqualTo(3));
            Assert.That(
                CountOccurrences(
                    result,
                    "#pragma multi_compile DOTS_INSTANCING_ON"),
                Is.EqualTo(programCount));
            Assert.That(
                CountOccurrences(result, "#pragma editor_sync_compilation"),
                Is.EqualTo(programCount));
            const string commonPassPath = "Assets/Omni/Core/Runtime/Sharders/RadialStencilPass.hlsl";
            StringAssert.Contains("#include \"" + commonPassPath + "\"", result);
            string commonPass = File.ReadAllText(commonPassPath);
            StringAssert.Contains("UNITY_VERTEX_INPUT_INSTANCE_ID", commonPass);
            StringAssert.Contains("UNITY_SETUP_INSTANCE_ID(input);", commonPass);
        }
        [Test]
        public void PrepareBrgShader_LocalVertexEntryInitializesDotsInstanceId()
        {
            const string source =
                "HLSLPROGRAM\n" +
                "#pragma vertex LocalVert\n" +
                "struct Attributes\n" +
                "{\n" +
                "    float4 positionOS : POSITION;\n" +
                "};\n" +
                "struct Varyings { float4 positionCS : SV_POSITION; };\n" +
                "Varyings LocalVert(Attributes input)\n" +
                "{\n" +
                "    Varyings output;\n" +
                "    return output;\n" +
                "}\n" +
                "ENDHLSL";

            string result = RadialSceneBrgEditorIntegration
                .PrepareBrgShaderProgramsForTests(source);

            StringAssert.Contains("UNITY_VERTEX_INPUT_INSTANCE_ID", result);
            StringAssert.Contains("UNITY_SETUP_INSTANCE_ID(input);", result);
            Assert.That(
                CountOccurrences(result, "UNITY_VERTEX_INPUT_INSTANCE_ID"),
                Is.EqualTo(1));
            Assert.That(
                CountOccurrences(result, "UNITY_SETUP_INSTANCE_ID(input);"),
                Is.EqualTo(1));
        }

        /// <summary>
        /// 頂点入力structがHLSLINCLUDEのinclude先にある実Shaderでも、BRG sidecarへ変換できます。
        /// Radial TerrainLitBasemapGenの<c>Vert(Attributes)</c>はTerrainLitPasses.hlsl側の
        /// structを使い、そのstructは既にinstance IDを持ちます。
        /// </summary>
        [Test]
        public void PrepareBrgShader_IncludedInputStructSetsUpInstanceId()
        {
            string sourcePath = RadialTestShaders.Path("Shaders/Terrain/TerrainLitBasemapGen.shader");
            string source = File.ReadAllText(sourcePath);

            string result = RadialSceneBrgEditorIntegration
                .PrepareBrgShaderProgramsForTests(source);

            Assert.That(
                CountOccurrences(result, "UNITY_SETUP_INSTANCE_ID(IN);"),
                Is.EqualTo(2));
            Assert.That(
                CountOccurrences(result, "struct Attributes"),
                Is.Zero,
                "include先のstructを本文へ複製してはいけません。");
        }

        /// <summary>
        /// 相対includeを元Shaderの位置と、include元ファイルの位置から順に解決します。
        /// </summary>
        [Test]
        public void PrepareBrgShader_RelativeIncludeChainFindsInputStruct()
        {
            const string source =
                "HLSLINCLUDE\n#include \"../Shared/Root.hlsl\"\nENDHLSL\n" +
                "HLSLPROGRAM\n#pragma vertex Vert\n" +
                "Varyings Vert(Attributes input)\n{\n    Varyings output;\n    return output;\n}\n" +
                "ENDHLSL";
            var requested = new List<string>();
            string Read(string path)
            {
                requested.Add(path);
                switch (path)
                {
                    case "Assets/Fixture/Shared/Root.hlsl":
                        return "#include \"Inputs.hlsl\"\n";
                    case "Assets/Fixture/Shared/Inputs.hlsl":
                        return "struct Attributes\n{\n    float4 positionOS : POSITION;\n" +
                            "    UNITY_VERTEX_INPUT_INSTANCE_ID\n};\n";
                    default:
                        return null;
                }
            }

            string result = RadialSceneBrgEditorIntegration.PrepareBrgShaderProgramsForTests(
                source, "Assets/Fixture/Shaders/Test.shader", Read);

            Assert.That(
                requested,
                Is.EqualTo(new[]
                {
                    "Assets/Fixture/Shared/Root.hlsl",
                    "Assets/Fixture/Shared/Inputs.hlsl"
                }));
            Assert.That(
                CountOccurrences(result, "UNITY_SETUP_INSTANCE_ID(input);"),
                Is.EqualTo(1));
            Assert.That(CountOccurrences(result, "struct Attributes"), Is.Zero);
        }

        /// <summary>
        /// include先のstructがinstance IDを持たない場合、共有宣言を書き換えずに変換を失敗させます。
        /// </summary>
        [Test]
        public void PrepareBrgShader_IncludedInputStructWithoutInstanceIdFails()
        {
            const string source =
                "HLSLINCLUDE\n#include \"Assets/Fixture/Inputs.hlsl\"\nENDHLSL\n" +
                "HLSLPROGRAM\n#pragma vertex Vert\n" +
                "Varyings Vert(Attributes input)\n{\n    Varyings output;\n    return output;\n}\n" +
                "ENDHLSL";
            string Read(string path)
            {
                if (path == "Assets/Fixture/Inputs.hlsl")
                {
                    return "struct Attributes\n{\n    float4 positionOS : POSITION;\n};\n";
                }

                return null;
            }

            BuildFailedException exception = Assert.Throws<BuildFailedException>(() =>
                RadialSceneBrgEditorIntegration.PrepareBrgShaderProgramsForTests(
                    source, "Assets/Fixture/Test.shader", Read));

            StringAssert.Contains("Assets/Fixture/Inputs.hlsl", exception.Message);
            StringAssert.Contains("without UNITY_VERTEX_INPUT_INSTANCE_ID", exception.Message);
        }

        /// <summary>
        /// ログで再現したTerrainLitBasemapGen比較Sceneを加算ロードしても、自動sidecar準備が
        /// <c>Vert(Attributes)</c>で止まらないことを確認します。
        /// </summary>
        [Test]
        public void PrepareLoadedSceneSidecars_TerrainBasemapScene_Succeeds()
        {
            const string scenePath =
                "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/16_TerrainLitBasemapGen.unity";
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            m_Scenes.Add(scene);

            string result =
                RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();

            Assert.That(result, Does.StartWith("Loaded Scene BRG sidecars ready:"));
            HashSet<Material> sources =
                RadialSceneBrgEditorIntegration.CollectSceneMaterialsForTests(scene);
            // Terrain閉包の元／Radial版と影の受け面です（名札はTextMeshProの材質を使わなくなった）。
            Assert.That(sources.Count, Is.GreaterThanOrEqualTo(3));
            foreach (Material source in sources)
            {
                AssertSidecarContract(source);
            }
        }

        /// <summary>
        /// 元MaterialのGUID名のsidecarが、変換元Radial ShaderのGUID名のBRG Shaderを参照し、
        /// Pass・Keyword・RenderQueue・Propertyを保ち、全PassのDOTS variantがcompileできることを確認します。
        /// </summary>
        private static void AssertSidecarContract(Material source)
        {
            string sourcePath = AssetDatabase.GetAssetPath(source);
            string sourceGuid = AssetDatabase.AssetPathToGUID(sourcePath);
            Material sidecar = AssetDatabase.LoadAssetAtPath<Material>(
                $"Assets/Radial/BRG/Materials/{sourceGuid}_BRG.mat");
            Assert.That(sidecar, Is.Not.Null, sourcePath);
            Assert.That(
                RadialSceneBrgEditorIntegration.TryResolveBrgShaderForTests(
                    source, out Shader radialBase, out string reason),
                Is.True,
                reason);
            Shader expected =
                RadialSceneBrgEditorIntegration.GetExpectedBrgShaderForTests(radialBase);
            Assert.That(sidecar.shader, Is.SameAs(expected), sourcePath);
            if (expected != radialBase)
            {
                // Shader GraphはGraph importerがDOTS variantを作るため元Graphを直接参照します。
                // ShaderLabだけが変換元GUID名の生成Shaderを持ちます。
                string baseGuid =
                    AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(radialBase));
                Assert.That(
                    AssetDatabase.GetAssetPath(sidecar.shader),
                    Is.EqualTo($"Assets/Radial/BRG/Shaders/{baseGuid}_BRG.shader"),
                    sourcePath);
            }
            Assert.That(sidecar.enableInstancing, Is.True, sourcePath);
            Assert.That(sidecar.IsKeywordEnabled("DOTS_INSTANCING_ON"), Is.True, sourcePath);
            Assert.That(sidecar.renderQueue, Is.EqualTo(source.renderQueue), sourcePath);
            foreach (string keyword in source.shaderKeywords)
            {
                Assert.That(sidecar.shaderKeywords, Does.Contain(keyword), sourcePath);
            }

            ShaderData baseData = ShaderUtil.GetShaderData(radialBase);
            ShaderData sidecarData = ShaderUtil.GetShaderData(sidecar.shader);
            Assert.That(
                sidecarData.SubshaderCount, Is.EqualTo(baseData.SubshaderCount), sourcePath);
            for (int subshaderIndex = 0;
                 subshaderIndex < sidecarData.SubshaderCount;
                 subshaderIndex++)
            {
                ShaderData.Subshader baseSubshader = baseData.GetSubshader(subshaderIndex);
                ShaderData.Subshader subshader = sidecarData.GetSubshader(subshaderIndex);
                // Unityはentry pragmaを持たないPassを黙って捨てるため、Pass名と順序の一致で
                // 変換がPassを失っていないことを確かめます（RENDER-BRG-MV-001）。
                Assert.That(
                    DescribePasses(subshader),
                    Is.EqualTo(DescribePasses(baseSubshader)),
                    sourcePath);
                for (int passIndex = 0; passIndex < subshader.PassCount; passIndex++)
                {
                    ShaderData.Pass pass = subshader.GetPass(passIndex);
                    foreach (UnityEditor.Rendering.ShaderType stage in new[]
                             {
                                 UnityEditor.Rendering.ShaderType.Vertex,
                                 UnityEditor.Rendering.ShaderType.Fragment
                             })
                    {
                        ShaderData.VariantCompileInfo compiled = pass.CompileVariant(
                            stage,
                            new[] { "DOTS_INSTANCING_ON" },
                            UnityEditor.Rendering.ShaderCompilerPlatform.D3D12,
                            BuildTarget.StandaloneWindows64);
                        Assert.That(
                            compiled.Success,
                            Is.True,
                            $"{sourcePath} pass={pass.Name} stage={stage}: " +
                            string.Join("; ", System.Array.ConvertAll(
                                compiled.Messages, message => message.message)));
                    }
                }
            }

            int propertyCount = source.shader.GetPropertyCount();
            for (int index = 0; index < propertyCount; index++)
            {
                string name = source.shader.GetPropertyName(index);
                if (!sidecar.HasProperty(name) || name.StartsWith("_RadialGlobal_"))
                {
                    continue;
                }

                switch (source.shader.GetPropertyType(index))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Float:
                    case UnityEngine.Rendering.ShaderPropertyType.Range:
                        float expectedFloat = source.GetFloat(name);
                        if (name == "_QueueControl" && expectedFloat < 0f)
                        {
                            // URPのShader Graph Material後処理は、新規作成したsidecarだけ未初期化(-1)を
                            // Auto(0)へ正規化します。どちらも自動Queueで、RenderQueueは上で一致を確認済みです。
                            Assert.That(sidecar.GetFloat(name), Is.EqualTo(-1f).Or.EqualTo(0f), name);
                            break;
                        }

                        Assert.That(sidecar.GetFloat(name), Is.EqualTo(expectedFloat), name);
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Color:
                        Assert.That(sidecar.GetColor(name), Is.EqualTo(source.GetColor(name)), name);
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector:
                        Assert.That(sidecar.GetVector(name), Is.EqualTo(source.GetVector(name)), name);
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Texture:
                        Assert.That(
                            sidecar.GetTexture(name), Is.SameAs(source.GetTexture(name)), name);
                        break;
                }
            }
        }

        private static string DescribePasses(ShaderData.Subshader subshader)
        {
            var names = new List<string>(subshader.PassCount);
            for (int index = 0; index < subshader.PassCount; index++)
            {
                names.Add(subshader.GetPass(index).Name);
            }

            return string.Join(", ", names);
        }

        /// <summary>
        /// 後続Materialの変換で失敗したら、先行Materialのsidecarと生成Shaderを書き換えません。
        /// 失敗内容には段階・元Material・影響Rendererを含めます。
        /// </summary>
        [Test]
        public void PrepareLoadedSceneSidecars_LaterConversionFailureWritesNothing()
        {
            const string bakedLitScenePath =
                "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules/01_BakedLit.unity";
            Scene bakedLit =
                EditorSceneManager.OpenScene(bakedLitScenePath, OpenSceneMode.Additive);
            m_Scenes.Add(bakedLit);
            Assert.That(
                RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                    forceRewrite: false, out RadialSceneBrgPreparationFailure initialFailure),
                Is.True,
                initialFailure?.ToString());

            Material failing = CreateMacroDeclaredInputMaterial(
                out string failingMaterialPath, out string failingShaderGuid);
            // 検証Sceneへ一時的に置き、TearDownのCloseSceneで保存せずに破棄します。
            CreateRenderer(bakedLit, failing, HideFlags.None);
            Dictionary<string, byte[]> before = SnapshotGeneratedBrgFiles();
            List<Material> bakedLitSidecars = LoadSidecarsForScene(bakedLit);
            Assert.That(bakedLitSidecars, Is.Not.Empty);

            bool prepared = RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                forceRewrite: true, out RadialSceneBrgPreparationFailure failure);

            Assert.That(prepared, Is.False);
            Assert.That(failure.Stage, Is.EqualTo(RadialSceneBrgPreparationStage.ConvertBrgShader));
            Assert.That(failure.SourceMaterialPath, Is.EqualTo(failingMaterialPath));
            StringAssert.Contains("Vert(MacroInput)", failure.Reason);
            Assert.That(failure.AffectedRendererTotal, Is.EqualTo(1));
            StringAssert.Contains("BRG Scene Material Test", failure.AffectedRenderers[0]);
            foreach (Material sidecar in bakedLitSidecars)
            {
                Assert.That(
                    EditorUtility.IsDirty(sidecar),
                    Is.False,
                    "先行Materialのsidecarを失敗した準備の途中で書き換えてはいけません: " +
                    AssetDatabase.GetAssetPath(sidecar));
            }

            Dictionary<string, byte[]> after = SnapshotGeneratedBrgFiles();
            Assert.That(after.Keys, Is.EquivalentTo(before.Keys));
            foreach (KeyValuePair<string, byte[]> file in before)
            {
                Assert.That(after[file.Key], Is.EqualTo(file.Value), file.Key);
            }

            Assert.That(
                File.Exists($"Assets/Radial/BRG/Shaders/{failingShaderGuid}_BRG.shader"),
                Is.False);
        }

        [Test]
        public void GalaxyTargetPixelEvidence_RequiresProjectedForegroundPixels()
        {
            const int width = 64;
            const int height = 64;
            var pixels = new Color32[width * height];
            for (int y = 25; y <= 39; y++)
            {
                for (int x = 25; x <= 39; x++)
                {
                    int dx = x - 32;
                    int dy = y - 32;
                    if (dx * dx + dy * dy <= 49)
                    {
                        pixels[y * width + x] = new Color32(180, 140, 90, 255);
                    }
                }
            }

            Assert.That(
                GalaxyWheelGpu.HasTargetPixelEvidenceForTests(
                    pixels, width, height, new Vector2(32.0f, 31.0f), 20.0f,
                    out double ratio),
                Is.True);
            Assert.That(ratio, Is.GreaterThanOrEqualTo(0.08));

            System.Array.Clear(pixels, 0, pixels.Length);
            Assert.That(
                GalaxyWheelGpu.HasTargetPixelEvidenceForTests(
                    pixels, width, height, new Vector2(32.0f, 31.0f), 20.0f,
                    out ratio),
                Is.False);
        }

        [Test]
        public void GalaxyMaskedTargetEvidence_LargeTargetUsesIdMaskInsteadOfInnerAnnulus()
        {
            const int width = 64;
            const int height = 64;
            var pixels = new Color32[width * height];
            var mask = new byte[pixels.Length];
            for (int y = 4; y < height - 4; y++)
            {
                for (int x = 4; x < width - 4; x++)
                {
                    int index = y * width + x;
                    pixels[index] = new Color32(150, 150, 150, 255);
                    mask[index] = 1;
                }
            }

            Assert.That(
                GalaxyWheelGpu.HasMaskedTargetPixelEvidenceForTests(
                    pixels,
                    mask,
                    width,
                    height,
                    out double coverage,
                    out float p90,
                    out int targetPixels,
                    out int outsidePixels),
                Is.True);
            Assert.That(coverage, Is.GreaterThan(0.7));
            Assert.That(p90, Is.GreaterThanOrEqualTo(12.0f / 255.0f));
            Assert.That(targetPixels, Is.EqualTo(56 * 56));
            Assert.That(outsidePixels, Is.EqualTo(width * height - targetPixels));

            System.Array.Clear(pixels, 0, pixels.Length);
            Assert.That(
                GalaxyWheelGpu.HasMaskedTargetPixelEvidenceForTests(
                    pixels,
                    mask,
                    width,
                    height,
                    out _,
                    out _,
                    out _,
                    out _),
                Is.False);
        }

        [Test]
        public void UnityIdentityView_DoesNotHideRadialCompatibleRenderers()
        {
            string path = Path.Combine(
                Directory.GetParent(Application.dataPath).FullName,
                "Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs");
            string source = File.ReadAllText(path);
            int begin = source.IndexOf(
                "private static void ApplyMaterialCompatibility",
                System.StringComparison.Ordinal);
            int end = source.IndexOf(
                "private static bool HideRendererForCamera",
                begin,
                System.StringComparison.Ordinal);
            Assert.That(begin, Is.GreaterThanOrEqualTo(0));
            Assert.That(end, Is.GreaterThan(begin));
            string compatibility = source.Substring(begin, end - begin);
            StringAssert.DoesNotContain(
                "RadialCompatibleStandardSceneRendererHidden", compatibility);
            StringAssert.DoesNotContain(
                "RadialCompatibleStandardSceneTerrainHidden", compatibility);
        }

        [Test]
        public void RewriteBrgRadialPropertyAccess_UsesDotsAwareLabelAccessor()
        {
            const string source =
                "CBUFFER_START(UnityPerMaterial)\n" +
                "    float _RadialGlobal_LabelVisible;\n" +
                "CBUFFER_END\n" +
                "clip(_RadialGlobal_LabelVisible - 0.5);";

            string result = RadialSceneBrgEditorIntegration
                .RewriteBrgRadialPropertyAccessForTests(source);

            StringAssert.DoesNotContain(
                "float _RadialGlobal_LabelVisible;",
                result);
            StringAssert.Contains(
                "clip(OmniRadialLabelVisibleValue() - 0.5);",
                result);
        }

        [Test]
        public void NormalizeGeneratedLineEndings_UsesSourceConvention()
        {
            const string mixed = "first\r\nsecond\nthird\rfourth";

            Assert.That(
                RadialSceneBrgEditorIntegration.NormalizeGeneratedLineEndingsForTests(
                    mixed,
                    "source\n"),
                Is.EqualTo("first\nsecond\nthird\nfourth"));
            Assert.That(
                RadialSceneBrgEditorIntegration.NormalizeGeneratedLineEndingsForTests(
                    mixed,
                    "source\r\n"),
                Is.EqualTo("first\r\nsecond\r\nthird\r\nfourth"));
        }

        [Test]
        public void RenameShaderDeclaration_IgnoresShaderTextInHeaderComment()
        {
            char quote = (char)34;
            string source =
                "// Shader " + quote + "CommentOnly" + quote + " must stay untouched.\n" +
                "Shader " + quote + "Omni/Source" + quote + "\n{\n}";

            string result = RadialSceneBrgEditorIntegration
                .RenameShaderDeclarationForTests(
                    source,
                    "Omni/Generated/BRG/test");

            StringAssert.Contains(
                "Shader " + quote + "CommentOnly" + quote,
                result);
            StringAssert.Contains(
                "Shader " + quote + "Omni/Generated/BRG/test" + quote,
                result);
            StringAssert.DoesNotContain(
                "Shader " + quote + "Omni/Source" + quote,
                result);
        }

        [Test]
        public void PlayerBuildManifest_DoesNotDependOnMutableEditorBackendMode()
        {
            string processor = File.ReadAllText(
                "Assets/Omni/Core/Editor/BatchRendering/RadialBrgSceneManifestBuildProcessor.cs");
            string integration = File.ReadAllText(
                "Assets/Omni/Core/Editor/BatchRendering/RadialSceneBrgEditorIntegration.cs");

            StringAssert.DoesNotContain(
                "RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.Legacy",
                processor);
            StringAssert.DoesNotContain(
                "RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.Legacy",
                integration);
        }

        /// <summary>
        /// Playerへ埋め込むSceneの処理が止まるときの文面です。sidecarの不足・古さには、利用者が次にすること（ManagerのScene BRGタブで
        /// 全体生成）を添えますが、MaterialやShaderの失敗には添えません（効かない直し方になる）。実際にsidecarの不足へ届く
        /// Materialを用意できないので、組み立ては<c>ComposeFailureMessage</c>を直接確かめます。
        /// </summary>
        [Test]
        public void PlayerBuildSceneProcessing_NonSidecarFailure_HasNoSidecarRemedy()
        {
            using (new OmniL10nLocaleScope("en"))
            {
                // 永続でないMaterialは、sidecarの対象にならない（検査されない）ので、資産のMaterialを使う。
                const string folder = "Assets/__RadialBrgRemedyTest";
                if (!AssetDatabase.IsValidFolder(folder))
                {
                    AssetDatabase.CreateFolder("Assets", "__RadialBrgRemedyTest");
                }
                m_TemporaryAssetFolders.Add(folder);
                var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
                AssetDatabase.CreateAsset(material, folder + "/NoSidecar.mat");
                Scene scene = CreateScene();
                CreateRenderer(scene, material, HideFlags.None);

                var thrown = Assert.Throws<BuildFailedException>(
                    () => new RadialBrgSceneManifestBuildProcessor().OnProcessScene(scene, null));

                // この Material は sidecar の不足ではなく「BRG の元の Material か対応する Shader が無い」で止まる。
                // 効かない直し方（sidecar の全体生成）を添えない。
                StringAssert.DoesNotContain("Generate Scene BRG sidecars", thrown.Message);
            }
        }

        [Test]
        public void PlayerBuildSceneProcessing_SidecarFailuresNameTheRemedyOthersDoNot()
        {
            using (new OmniL10nLocaleScope("en"))
            {
                foreach (string reason in new[]
                         {
                             "BRG sidecar is missing: Assets/A.mat",
                             "BRG sidecar is stale: Assets/A.mat; storedHash=a; currentHash=b",
                             "Scene BRG manifest is missing.",
                         })
                {
                    StringAssert.Contains("Generate Scene BRG sidecars",
                        RadialBrgSceneManifestBuildProcessor.ComposeFailureMessage(reason), reason);
                    StringAssert.StartsWith(reason, RadialBrgSceneManifestBuildProcessor.ComposeFailureMessage(reason));
                }

                const string other = "BRG source Material or supported Shader is missing.";
                Assert.That(RadialBrgSceneManifestBuildProcessor.ComposeFailureMessage(other), Is.EqualTo(other));
            }
        }

        [Test]
        public void BrgPropertyChange_TransformAndPose_DoNotRequestFullRebuild()
        {
            Scene scene = CreateScene();
            var target = new GameObject("Logical BRG target");
            SceneManager.MoveGameObjectToScene(target, scene);
            Omni.Logical.Transform logical = target.AddComponent<Omni.Logical.Transform>();

            Assert.That(
                RadialSceneBrgEditorIntegration
                    .RequiresBrgRebuildForPropertyObjectForTests(target.transform),
                Is.False,
                "通常Transform姿勢はTransformAccessArrayの増分更新へ任せます。");
            Assert.That(
                RadialSceneBrgEditorIntegration
                    .RequiresBrgRebuildForPropertyObjectForTests(logical),
                Is.False,
                "Logical姿勢はRenderPoseChangedのresident更新へ任せます。");
        }

        [Test]
        public void BrgPropertyChange_RendererCompatibilityAndGameObjectState_RequestRebuild()
        {
            Scene scene = CreateScene();
            var target = new GameObject("BRG compatibility target");
            SceneManager.MoveGameObjectToScene(target, scene);
            MeshFilter filter = target.AddComponent<MeshFilter>();
            MeshRenderer renderer = target.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = CreateMaterial("BRG compatibility");

            Assert.That(
                RadialSceneBrgEditorIntegration
                    .RequiresBrgRebuildForPropertyObjectForTests(renderer),
                Is.True);
            Assert.That(
                RadialSceneBrgEditorIntegration
                    .RequiresBrgRebuildForPropertyObjectForTests(filter),
                Is.True);
            Assert.That(
                RadialSceneBrgEditorIntegration
                    .RequiresBrgRebuildForPropertyObjectForTests(target),
                Is.True,
                "active/layer/static/hideFlagsはeligibilityまたはBatchKeyを変えます。");
            Assert.That(
                RadialSceneBrgEditorIntegration
                    .RequiresMembershipPatchForPropertyObjectForTests(renderer),
                Is.True,
                "未登録Rendererの初期property通知は全Rebuildより先にPatchへ分類します。");
            Assert.That(
                RadialSceneBrgEditorIntegration
                    .RequiresMembershipPatchForPropertyObjectForTests(filter),
                Is.True);
            Assert.That(
                RadialSceneBrgEditorIntegration
                    .RequiresMembershipPatchForPropertyObjectForTests(target),
                Is.True);
        }

        [Test]
        public void StableResidentCache_ProductDefaultStaysEnabledAndDiagnosticsRemainAutomatable()
        {
            string batchServiceSource = File.ReadAllText(
                "Assets/Omni/Core/Runtime/BatchRendering/" +
                "RadialSceneBatchRendererService.cs");
            string renderSystemSource = File.ReadAllText(
                "Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs");
            string diagnosticsSource = File.ReadAllText(
                "Assets/Omni/Core/Editor/BatchRendering/" +
                "RadialSceneResidentCacheDiagnostics.cs");

            StringAssert.Contains(
                "s_StableResidentCacheEnabledForDebug = true",
                batchServiceSource,
                "Stable Resident Cacheの製品既定値は有効です。");
            StringAssert.Contains(
                "s_PreciseBasisResidentCacheEnabledForDebug = true",
                renderSystemSource,
                "Precise Basis Resident Cacheの製品既定値は有効です。");
            StringAssert.Contains(
                "ReportPreciseBasisResidentState()",
                diagnosticsSource);
            StringAssert.Contains(
                "SetPreciseBasisResidentState(bool enabled)",
                diagnosticsSource);
            StringAssert.DoesNotContain(
                "EditorPrefs",
                diagnosticsSource,
                "販売版の挙動をローカルEditorPrefsで変更しません。");
            StringAssert.DoesNotContain("[MenuItem", diagnosticsSource);
        }

        [Test]
        public void EditorRefreshBoundary_DrainsBrgRequestWithoutExecuteAlwaysUpdate()
        {
            string source = File.ReadAllText(
                "Assets/Omni/Core/Editor/BatchRendering/" +
                "RadialSceneBrgEditorIntegration.cs");

            int flush = source.IndexOf(
                "private static void FlushRefresh()",
                System.StringComparison.Ordinal);
            int nextMethod = source.IndexOf(
                "private static void ApplyQueuedServiceChanges",
                flush,
                System.StringComparison.Ordinal);
            Assert.That(flush, Is.GreaterThanOrEqualTo(0));
            Assert.That(nextMethod, Is.GreaterThan(flush));
            string flushBody = source.Substring(flush, nextMethod - flush);
            StringAssert.Contains(
                "ApplyQueuedServiceChanges(fullRebuild);",
                flushBody,
                "Edit ModeでExecuteAlways.Updateを待つとBRG要求が残留し、" +
                "Legacy全件Repaintへ戻ります。");

            int end = source.IndexOf(
                "private static void OnProjectChanged()",
                nextMethod,
                System.StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(nextMethod));
            string applyBody = source.Substring(nextMethod, end - nextMethod);
            StringAssert.Contains(
                "RadialSceneBatchRendererService.ProcessPendingChanges();",
                applyBody,
                "同じEditor更新境界でBRG所有権のcommitまで完了させます。");
        }

        private static int CountOccurrences(string source, string value) => Omni.Editor.Manager.Tests.TestSourceText.CountOccurrences(source, value);

        private Scene CreateScene()
        {
            NewSceneMode mode =
                m_Scenes.Count == 0 ? NewSceneMode.Single : NewSceneMode.Additive;
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, mode);
            m_Scenes.Add(scene);
            return scene;
        }

        private static bool HasAncestorNamed(Transform transform, string name)
        {
            for (Transform current = transform; current != null; current = current.parent)
            {
                if (string.Equals(
                        current.name,
                        name,
                        System.StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
        private static string GetHierarchyPath(Transform transform)
        {
            string path = transform.name;
            for (Transform current = transform.parent;
                 current != null;
                 current = current.parent)
            {
                path = current.name + "/" + path;
            }

            return path;
        }
        /// <summary>
        /// 入力structをmacro展開で宣言するShaderと、それを使う永続Materialを一時フォルダーへ作ります。
        /// Shaderとしては正しくcompileできますが、BRG生成器の本文解析では宣言を見つけられません。
        /// パス順でFunctions検証Materialより後ろへ並ぶよう、Assets直下のZz接頭辞にします。
        /// </summary>
        private Material CreateMacroDeclaredInputMaterial(
            out string materialPath,
            out string shaderGuid)
        {
            const string folder = "Assets/ZzOmniBrgTransactionTest";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                AssetDatabase.CreateFolder("Assets", "ZzOmniBrgTransactionTest");
            }
            m_TemporaryAssetFolders.Add(folder);

            string shaderPath = folder + "/MacroDeclaredInput.shader";
            File.WriteAllText(
                shaderPath,
                "Shader \"Hidden/Omni/Tests/BrgMacroDeclaredInput\"\n" +
                "{\n" +
                "    Properties\n" +
                "    {\n" +
                "        [HideInInspector] _RadialGlobal_UseRadialTransform(\"_RadialGlobal_UseRadialTransform\", Float) = 0\n" +
                "    }\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Pass\n" +
                "        {\n" +
                "            HLSLPROGRAM\n" +
                "            #pragma vertex Vert\n" +
                "            #pragma fragment Frag\n" +
                "            #define OMNI_TEST_DECLARE_INPUT(name) struct name { float4 positionOS : POSITION; };\n" +
                "            OMNI_TEST_DECLARE_INPUT(MacroInput)\n" +
                "            struct MacroOutput { float4 positionCS : SV_POSITION; };\n" +
                "            MacroOutput Vert(MacroInput input)\n" +
                "            {\n" +
                "                MacroOutput output;\n" +
                "                output.positionCS = input.positionOS;\n" +
                "                return output;\n" +
                "            }\n" +
                "            half4 Frag(MacroOutput input) : SV_Target { return 1; }\n" +
                "            ENDHLSL\n" +
                "        }\n" +
                "    }\n" +
                "}\n");
            AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            Assert.That(shader, Is.Not.Null);
            Assert.That(shader.isSupported, Is.True);
            shaderGuid = AssetDatabase.AssetPathToGUID(shaderPath);

            materialPath = folder + "/MacroDeclaredInput.mat";
            var material = new Material(shader) { name = "MacroDeclaredInput" };
            AssetDatabase.CreateAsset(material, materialPath);
            return AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        }

        /// <summary>生成済みBRG Material・Shader・Manifestの内容を読み取ります。</summary>
        private static Dictionary<string, byte[]> SnapshotGeneratedBrgFiles()
        {
            var files = new Dictionary<string, byte[]>();
            foreach (string directory in new[]
                     {
                         "Assets/Radial/BRG/Materials",
                         "Assets/Radial/BRG/Shaders",
                         "Assets/Radial/BRG/Editor"
                     })
            {
                foreach (string path in Directory.GetFiles(directory))
                {
                    files[path.Replace('\\', '/')] = File.ReadAllBytes(path);
                }
            }

            return files;
        }

        /// <summary>Scene内の元Materialに対応する既存sidecarを読み込みます。</summary>
        private static List<Material> LoadSidecarsForScene(Scene scene)
        {
            var sidecars = new List<Material>();
            foreach (Material source in
                     RadialSceneBrgEditorIntegration.CollectSceneMaterialsForTests(scene))
            {
                string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
                Material sidecar = AssetDatabase.LoadAssetAtPath<Material>(
                    $"Assets/Radial/BRG/Materials/{guid}_BRG.mat");
                if (sidecar != null)
                {
                    sidecars.Add(sidecar);
                }
            }

            return sidecars;
        }

        /// <summary>
        /// BRG Shaderは追跡しない生成物（Assets/Radial/BRG）なので、以前の生成が残っている前提にせず、
        /// RadialStencilOnlyを使う一時MaterialのRendererをアクティブSceneへ置き、sidecar準備で生成させます。
        /// </summary>
        private void EnsureStencilBrgShaderGenerated()
        {
            const string folder = "Assets/__RadialBrgStencilShaderSource";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                AssetDatabase.CreateFolder("Assets", "__RadialBrgStencilShaderSource");
            }
            m_TemporaryAssetFolders.Add(folder);
            var stencil = new Material(AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Developer/Verification/Core/Shaders/RadialStencilOnly.shader"));
            AssetDatabase.CreateAsset(stencil, folder + "/RadialStencil.mat");
            var owner = new GameObject("BRG Shader Source");
            try
            {
                owner.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                owner.AddComponent<MeshRenderer>().sharedMaterial = stencil;
                bool prepared = RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                    false, out RadialSceneBrgPreparationFailure failure);
                string failureReason = string.Empty;
                if (failure != null)
                {
                    failureReason = failure.Reason;
                }
                Assert.That(prepared, Is.True, failureReason);
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>
        /// WashiLightControllerのように明示登録RendererへPlay中に割り当てた照明ごとの複製は、
        /// backendと同じ規則（検証済みsidecar shaderへ変換できるか）でPlay前検証を通します。
        /// 登録されていない非永続Materialは従来どおり拒否します。
        /// </summary>
        [Test]
        public void NormalizeMaterialSources_RegisteredRendererRuntimeCloneUsesBackendRule()
        {
            Material authoring = CreateInstancedMaterial("Universal Render Pipeline/Unlit", "WashiLight test");
            Material sidecar = CreateInstancedMaterial("Universal Render Pipeline/Lit", "WashiLight test sidecar");
            Material clone = CreateInstancedMaterial("Universal Render Pipeline/Unlit", "Light 1 WashiLight test");
            var manifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
            manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry>
            {
                CreateEntry(authoring, sidecar, "test-hash"),
            });
            var owner = new GameObject("WashiLight runtime clone test");
            owner.AddComponent<MeshFilter>();
            MeshRenderer renderer = owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = clone;
            RadialBatchInstanceHandle handle = default;
            try
            {
                handle = RadialBatchRendererRegistry.Register(renderer);
                Assert.That(
                    RadialSceneBrgEditorIntegration.TryNormalizeMaterialSourcesForTests(
                        new HashSet<Material> { clone },
                        manifest,
                        out HashSet<Material> normalized,
                        out string reason),
                    Is.True,
                    reason);
                Assert.That(normalized, Is.Empty, "照明ごとの複製を正本として扱ってはいけません。");

                RadialBatchRendererRegistry.Unregister(handle);
                handle = default;
                Assert.That(
                    RadialSceneBrgEditorIntegration.TryNormalizeMaterialSourcesForTests(
                        new HashSet<Material> { clone },
                        manifest,
                        out _,
                        out string unregisteredReason),
                    Is.False);
                StringAssert.Contains("not a persistent asset", unregisteredReason);
            }
            finally
            {
                RadialBatchRendererRegistry.Unregister(handle);
                Object.DestroyImmediate(owner);
                Object.DestroyImmediate(manifest);
            }
        }

        /// <summary>実行時Materialへ後から書いた値が、次の同期でBRG複製へ反映されます。</summary>
        [Test]
        public void RuntimeMaterialCache_SyncPropertiesCopiesLaterSourceValues()
        {
            Material authoring = CreateInstancedMaterial("Universal Render Pipeline/Unlit", "Sync test");
            Material sidecar = CreateInstancedMaterial("Universal Render Pipeline/Lit", "Sync test sidecar");
            Material runtime = CreateInstancedMaterial("Universal Render Pipeline/Unlit", "Sync test runtime");
            var manifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
            manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry>
            {
                CreateEntry(authoring, sidecar, "test-hash"),
            });
            var cache = new RadialBrgRuntimeMaterialCache();
            try
            {
                runtime.SetColor("_BaseColor", Color.red);
                Assert.That(cache.TryResolve(runtime, manifest, out Material copy), Is.True);
                Assert.That(copy.shader, Is.SameAs(sidecar.shader));
                Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.red));

                runtime.SetColor("_BaseColor", Color.green);
                Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.red), "同期前は生成時の値です。");
                cache.SyncProperties();
                Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.green));
            }
            finally
            {
                cache.Dispose();
                Object.DestroyImmediate(manifest);
            }
        }

        [TestCase("shader")]
        [TestCase("instancing")]
        [TestCase("manifest")]
        public void RuntimeMaterialCache_WarmBindingAgreesWithFreshResolution(string change)
        {
            Material authoring = CreateInstancedMaterial("Universal Render Pipeline/Unlit", "Source");
            Material sidecar = CreateInstancedMaterial("Universal Render Pipeline/Lit", "Sidecar");
            Material runtime = CreateInstancedMaterial("Universal Render Pipeline/Unlit", "Runtime");
            var manifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
            using var warm = new RadialBrgRuntimeMaterialCache();
            using var cold = new RadialBrgRuntimeMaterialCache();
            var entries = new List<RadialBrgMaterialManifestEntry> { CreateEntry(authoring, sidecar, "A") };
            try
            {
                manifest.ReplaceEntries(entries);
                Assert.That(warm.TryResolve(runtime, manifest, out Material original), Is.True);
                if (change == "shader") runtime.shader = sidecar.shader;
                if (change == "instancing") runtime.enableInstancing = false;
                if (change == "manifest") manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry>());
                Assert.That(cold.TryResolve(runtime, manifest, out _), Is.False, "対照に対応する sidecar は無い");
                Assert.That(warm.TryResolve(runtime, manifest, out Material unavailable), Is.False);
                Assert.That(unavailable, Is.Null);
                runtime.shader = authoring.shader;
                runtime.enableInstancing = true;
                manifest.ReplaceEntries(entries);
                Assert.That(warm.TryResolve(runtime, manifest, out Material restored), Is.True);
                Assert.That(restored.shader, Is.SameAs(original.shader));
                var secondSidecar = CreateInstancedMaterial("Universal Render Pipeline/Simple Lit", "Second sidecar");
                manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry> { CreateEntry(authoring, secondSidecar, "B") });
                Assert.That(warm.TryResolve(runtime, manifest, out Material second), Is.True);
                Assert.That(second.shader, Is.SameAs(secondSidecar.shader));
                Assert.That(original.shader, Is.SameAs(sidecar.shader), "BRG が参照中の旧登録も解放まで有効");
                warm.Prune(new HashSet<Material> { second });
                Assert.That(original == null, Is.True);
                Assert.That(second != null, Is.True);
            }
            finally { Object.DestroyImmediate(manifest); }
        }

        private Material CreateInstancedMaterial(string shaderName, string name)
        {
            Shader shader = Shader.Find(shaderName);
            Assert.That(shader, Is.Not.Null, shaderName);
            var material = new Material(shader)
            {
                name = name,
                enableInstancing = true,
            };
            m_Materials.Add(material);
            return material;
        }

        private static System.Func<MeshRenderer, int, Material, bool> ReadUnmappedSceneMaterialPredicate()
        {
            FieldInfo field = typeof(RadialSceneBatchRendererExclusion).GetField(
                "s_UnmappedSceneMaterial",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null,
                "RadialSceneBatchRendererExclusion.s_UnmappedSceneMaterial was not found.");
            return (System.Func<MeshRenderer, int, Material, bool>)field.GetValue(null);
        }

        private Material CreateMaterial(string name)
        {
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"))
            {
                name = name
            };
            m_Materials.Add(material);
            return material;
        }

        private static RadialBrgMaterialManifestEntry CreateEntry(
            Material source,
            Material sidecar,
            string dependencyHash)
        {
            var entry = new RadialBrgMaterialManifestEntry();
            entry.Initialize(source, sidecar, dependencyHash);
            return entry;
        }

        private static MeshRenderer CreateRenderer(
            Scene scene,
            Material material,
            HideFlags hideFlags)
        {
            var owner = new GameObject("BRG Scene Material Test")
            {
                hideFlags = hideFlags
            };
            SceneManager.MoveGameObjectToScene(owner, scene);
            owner.AddComponent<MeshFilter>();
            MeshRenderer renderer = owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }
    }
}
