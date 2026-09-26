using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Converter;
using Omni.Editor.BatchRendering;
using Omni.Editor.Diagnostics;
using UnityEditor;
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
        private Scene m_PreviewScene;

        [TearDown]
        public void TearDown()
        {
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
                "Assets/Development/Tests/EditMode/OmniManager/__RadialBrgSceneMaterialCollectionTests.unity");
            m_TemporaryScenePaths.Add(temporaryPath);
            Assert.That(EditorSceneManager.SaveScene(target, temporaryPath), Is.True);
            Scene other = CreateScene();
            Material targetMaterial = CreateMaterial("Target");
            Material otherSceneMaterial = CreateMaterial("OtherScene");
            Material dontSaveMaterial = CreateMaterial("DontSave");

            CreateRenderer(target, targetMaterial, HideFlags.None);
            CreateRenderer(target, dontSaveMaterial, HideFlags.DontSaveInEditor);
            CreateRenderer(other, otherSceneMaterial, HideFlags.None);

            HashSet<Material> result =
                RadialSceneBrgEditorIntegration.CollectSceneMaterialsForTests(target);

            Assert.That(result.Contains(targetMaterial), Is.True);
            Assert.That(result.Contains(otherSceneMaterial), Is.False);
            Assert.That(result.Contains(dontSaveMaterial), Is.False);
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
                "Assets/Omni/Verification/Functions/Shaders/Materials/01_BakedLit_Source.mat";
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
                "Assets/Omni/Verification/Functions/Shaders/Modules/01_BakedLit.unity";
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            m_Scenes.Add(scene);

            string result =
                RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();

            Assert.That(result, Does.StartWith("Loaded Scene BRG sidecars ready:"));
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
                "Assets/Omni/Runtime/Sharders/RadialStencilOnly.shader");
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

        /// <summary>StencilOnlyの旧Shader参照はHash一致でも鮮度判定を通過しません。</summary>
        [Test]
        public void IsEntryCurrent_StencilOnlyOriginalShaderReference_IsStale()
        {
            const string radialShaderPath =
                "Assets/Omni/Runtime/Sharders/RadialStencilOnly.shader";
            Shader radialShader = AssetDatabase.LoadAssetAtPath<Shader>(radialShaderPath);
            Assert.That(radialShader, Is.Not.Null, radialShaderPath);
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
        /// Radial座標へ移動しません。BRG Shaderは必ず生成済みRadial Materialから解決します。
        /// </summary>
        [Test]
        public void ResolveBrgShader_GalaxySourceUsesGeneratedRadialShader()
        {
            const string sourcePath =
                "Assets/Development/Tests/LegacyScenarios/Galaxy/Materials/GalaxyMoon.mat";
            Material source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            Assert.That(source, Is.Not.Null, sourcePath);

            string radialPath =
                RadialMaterialConverter.GetOmniMaterialOutputPath(source);
            Material radial = AssetDatabase.LoadAssetAtPath<Material>(radialPath);
            Assert.That(radial, Is.Not.Null, radialPath);
            Assert.That(radial.shader, Is.Not.Null, radialPath);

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
                Is.EqualTo(
                    "Assets/Omni/Radial/Universal Render Pipeline/Shaders/Lit.shader"),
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
                "#include_with_pragmas \"Assets/Omni/Runtime/Sharders/RadialObjectMotionVectors.hlsl\"";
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
            StringAssert.Contains(
                "#include \"Assets/Omni/Runtime/Sharders/RadialObjectMotionVectors.hlsl\"",
                result);
            StringAssert.DoesNotContain("#define DOTS_INSTANCING_ON 1", result);
        }

        /// <summary>StencilOnlyのForward・Picking・SceneSelectionをすべてDOTS専用化します。</summary>
        [Test]
        public void PrepareBrgShader_StencilOnlyRequiresDotsPathInEveryProgram()
        {
            const string sourcePath =
                "Assets/Omni/Runtime/Sharders/RadialStencilOnly.shader";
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
            const string commonPassPath =
                "Assets/Omni/Runtime/Sharders/RadialStencilPass.hlsl";
            StringAssert.Contains(commonPassPath, result);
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
                "Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs");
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
                "Assets/Omni/Editor/BatchRendering/RadialBrgSceneManifestBuildProcessor.cs");
            string integration = File.ReadAllText(
                "Assets/Omni/Editor/BatchRendering/RadialSceneBrgEditorIntegration.cs");

            StringAssert.DoesNotContain(
                "RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.Legacy",
                processor);
            StringAssert.DoesNotContain(
                "RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.Legacy",
                integration);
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
                "Assets/Omni/Runtime/BatchRendering/" +
                "RadialSceneBatchRendererService.cs");
            string renderSystemSource = File.ReadAllText(
                "Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs");
            string diagnosticsSource = File.ReadAllText(
                "Assets/Omni/Editor/BatchRendering/" +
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
                "Assets/Omni/Editor/BatchRendering/" +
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

        private static int CountOccurrences(string source, string value)
        {
            int count = 0;
            int index = 0;
            while ((index = source.IndexOf(
                value,
                index,
                System.StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }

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
