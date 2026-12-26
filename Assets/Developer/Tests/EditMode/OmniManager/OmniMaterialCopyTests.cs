using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Converter;
using Omni.Editor.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Scope = Omni.Converter.OmniMaterialShaderSwitchService.ReferenceScope;
using Service = Omni.Converter.OmniMaterialShaderSwitchService;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// その場で書き換えられない Material の写しです。写しの名前と GUID が元の番号だけで決まり、記録が無くても、
    /// 消えた写しを作り直せて、元へ戻せることを確かめます。
    /// </summary>
    public sealed class OmniMaterialCopyTests
    {
        private const string Folder = "Assets/__OmniMaterialCopyTests";
        private const string ScenePath = Folder + "/Copies.unity";
        private Shader m_Source;
        private Shader m_Target;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(Folder));
            m_Source = Shader.Find("Universal Render Pipeline/Lit");
            m_Target = Shader.Find("Universal Render Pipeline/Unlit");
            OmniShaderCatalogResolver.SetPairForTests(m_Source, m_Target);
            OmniMaterialCopyTestScope.Begin();
            Service.SetProjectDirtySceneGuardOverrideForTests(true);
        }

        [TearDown]
        public void TearDown()
        {
            Service.SetProjectDirtySceneGuardOverrideForTests(false);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            OmniMaterialCopyTestScope.End();
            OmniShaderCatalogResolver.ResetForTests();
            AssetDatabase.DeleteAsset(Folder);
        }

        [Test]
        public void 写しの番号は元の番号だけで決まり_作り直しても元を移動しても変わらない()
        {
            Material original = CreateVariant("Moved");
            Material copy = ApplyTo(original);
            string path = AssetDatabase.GetAssetPath(copy), guid = AssetDatabase.AssetPathToGUID(path);
            string sourceGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(original));
            Assert.That(guid, Is.EqualTo(OmniMaterialCopies.ComputeGuid(OmniMaterialCopies.Kind.Radial, sourceGuid, 2100000)));
            Assert.That(Path.GetFileName(path), Is.EqualTo(sourceGuid + "_2100000.mat"));

            AssetDatabase.DeleteAsset(path);
            Assert.That(AssetDatabase.RenameAsset(AssetDatabase.GetAssetPath(original), "Renamed"), Is.Empty);
            copy = ApplyTo(original);

            Assert.That(AssetDatabase.GetAssetPath(copy), Is.EqualTo(path));
            Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(guid));
            Assert.That(Service.TryGetManagedReplacementSource(copy, out Material source), Is.True);
            Assert.That(source, Is.EqualTo(original));
        }

        [Test]
        public void 開いているSceneの消えた写しは_同じ番号で作り直されて_標準へ戻せる()
        {
            Material variant = CreateVariant("InScene");
            Renderer renderer = CreateRenderer(variant);
            Material copy = ApplyTo(variant);
            Assert.That(renderer.sharedMaterial, Is.EqualTo(copy));
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath);
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(copy));

            // Assets/Radial を消して、Scene を開き直した状態です。
            AssetDatabase.DeleteAsset(OmniMaterialCopyTestScope.Root);
            EditorSceneManager.OpenScene(ScenePath);
            renderer = Object.FindAnyObjectByType<Renderer>();
            Assert.That(renderer.sharedMaterial == null, Is.True, "前提: 参照が切れている");

            Assert.That(Service.RestoreMissingCopies(Scope.LoadedScenes), Is.EqualTo(1));
            Assert.That(renderer.sharedMaterial != null, Is.True, "作り直した写しへ参照が戻りません。");
            Assert.That(renderer.sharedMaterial.shader, Is.EqualTo(m_Target));
            Assert.That(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(renderer.sharedMaterial)), Is.EqualTo(guid));
            Assert.That(Service.RestoreMissingCopies(Scope.LoadedScenes), Is.Zero, "2 回目は何もしません。");

            Assert.That(Service.RevertLoadedScenes(dryRun: false).Succeeded, Is.True);
            Assert.That(renderer.sharedMaterial, Is.EqualTo(variant));
        }

        [Test]
        public void Prefabだけが参照する消えた写しも_Project全体では作り直される()
        {
            Material variant = CreateVariant("InPrefab");
            Renderer renderer = CreateRenderer(variant);
            string prefabPath = Folder + "/Copy.prefab";
            ApplyTo(variant);
            PrefabUtility.SaveAsPrefabAsset(renderer.gameObject, prefabPath);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(OmniMaterialCopyTestScope.Root);

            Assert.That(Service.RestoreMissingCopies(Scope.LoadedScenes), Is.Zero, "開いている Scene とは関わりがありません。");
            Assert.That(Service.RestoreMissingCopies(Scope.ProjectAssets), Is.EqualTo(1));
            Assert.That(Service.RevertProjectAssets(new[] { variant }, dryRun: false).Succeeded, Is.True);
            Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath).GetComponent<Renderer>().sharedMaterial, Is.EqualTo(variant));
            Assert.That(OmniMaterialCopyTestScope.Radial, Is.Empty);
        }

        [Test]
        public void 消えた写しを指すSceneは_作り直すまで_ビルドの番人が見つける()
        {
            Material copy = ApplyTo(CreateVariant("InBuild"));
            CreateRenderer(copy);
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.That(FilesWithMissingOutputs(), Has.No.Member(ScenePath));

            AssetDatabase.DeleteAsset(OmniMaterialCopyTestScope.Root);
            Assert.That(FilesWithMissingOutputs(), Has.Member(ScenePath));

            Service.RestoreMissingCopies(Scope.ProjectAssets);
            Assert.That(FilesWithMissingOutputs(), Has.No.Member(ScenePath));
        }

        private static List<string> FilesWithMissingOutputs() =>
            Omni.Editor.Build.OmniRadialBuildPreparation.CollectFilesWithMissingOutputs(new[] { ScenePath });

        /// <summary>描画しただけで写しの中身が変わると、作り直した写しと同じにならず、Scene BRG の補助の材質が「古い」になります。</summary>
        [Test]
        public void 描画しただけの写しは保存せず_編集した写しは保存する()
        {
            // 本物の対数用シェーダーを使います。
            OmniShaderCatalogResolver.ResetForTests();
            Shader radial = OmniStandardUrpSources.EnsureGenerated("Shaders/Lit.shader", out string reason);
            Assert.That(radial != null, Is.True, reason);
            // Package の既定の Material は、MotionVectors の Pass を切っています。描画すると、URP が有効にします。
            Material copy = ApplyTo(AssetDatabase.LoadAssetAtPath<Material>("Packages/com.unity.render-pipelines.universal/Runtime/Materials/Lit.mat"));
            Assert.That(copy.shader, Is.EqualTo(radial));
            string path = AssetDatabase.GetAssetPath(copy), written = File.ReadAllText(path);
            CreateRenderer(copy).transform.position = new Vector3(0f, 0f, 5f);
            Camera camera = new GameObject("Eye").AddComponent<Camera>();
            RenderTexture target = RenderTexture.GetTemporary(64, 64, 16);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                Assert.That(EditorUtility.IsDirty(copy), Is.True, "前提: 描画で「変更あり」になる");
                AssetDatabase.SaveAssets();
                Assert.That(File.ReadAllText(path), Is.EqualTo(written), "描画の後の保存");

                copy.SetFloat("_Cull", 1f);
                AssetDatabase.SaveAssets();
                Assert.That(File.ReadAllText(path), Does.Contain("- _Cull: 1"), "編集の後の保存");
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        /// <summary>後から保存されると、Scene BRG の補助の材質が「古い」になって、ビルドが止まります。</summary>
        [Test]
        public void ビルドするSceneが使う_編集した写しは_ビルドの前に保存する()
        {
            Material variant = CreateVariant("Built");
            CreateRenderer(variant);
            Material copy = ApplyTo(variant);
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), ScenePath);
            var manifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
            try
            {
                var entry = new RadialBrgMaterialManifestEntry();
                entry.Initialize(copy, null, "old", true, string.Empty);
                manifest.ReplaceEntries(new List<RadialBrgMaterialManifestEntry> { entry });
                copy.SetFloat("_Cull", 1f);
                EditorUtility.SetDirty(copy);

                HashSet<Material> committed = RadialSceneBrgEditorIntegration.CommitDirtyBuildMaterialSources(manifest, new[] { ScenePath });

                Assert.That(committed, Is.EquivalentTo(new[] { copy }));
                Assert.That(File.ReadAllText(AssetDatabase.GetAssetPath(copy)), Does.Contain("- _Cull: 1"));
            }
            finally
            {
                Object.DestroyImmediate(manifest);
            }
        }

        [Test]
        public void モデルの中の材質は_その場で変えずに_1つずつ別の写しにする()
        {
            string path = Folder + "/Model.obj";
            File.WriteAllText(Folder + "/Model.mtl", "newmtl First\nKd 1 0 0\nnewmtl Second\nKd 0 1 0\n");
            File.WriteAllText(path, "mtllib Model.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nv 0 0 1\nusemtl First\nf 1 2 3\nusemtl Second\nf 1 2 4\n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            Material[] inside = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Material>().ToArray();
            Assert.That(inside, Has.Length.EqualTo(2), "前提: モデルの中に材質が 2 つある");
            Shader before = inside[0].shader;
            OmniShaderCatalogResolver.SetPairForTests(before, m_Target);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            Renderer renderer = instance.GetComponentInChildren<Renderer>();
            Material[] originals = renderer.sharedMaterials;

            Service.Plan plan = Service.Analyze(inside);
            Assert.That(plan.Items, Is.Empty, "モデルの中の材質を、その場で書き換えようとしました。");
            Assert.That(plan.BuiltInItems, Has.Count.EqualTo(2), string.Join("\n", plan.Issues));
            Service.Result applied = Service.Apply(plan);
            Assert.That(applied.Succeeded, Is.True, applied.Reason);

            Assert.That(inside.All(material => material.shader == before), Is.True);
            Assert.That(renderer.sharedMaterials.Distinct().Count(), Is.EqualTo(2));
            Assert.That(renderer.sharedMaterials.All(material => material.shader == m_Target && (material.hideFlags & HideFlags.NotEditable) == 0), Is.True);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            Assert.That(renderer.sharedMaterials.All(material => material.shader == m_Target), Is.True, "モデルを取り込み直すと標準へ戻りました。");

            Assert.That(Service.RevertLoadedScenes(dryRun: false).Succeeded, Is.True);
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
        }

        [Test]
        public void 標準へ戻している間に編集した元の値が_次の切り替えの写しに入る()
        {
            Material variant = CreateVariant("Edited");
            Renderer renderer = CreateRenderer(variant);
            Material copy = ApplyTo(variant);
            Assert.That(Service.Revert(new[] { variant }, dryRun: false).Succeeded, Is.True);
            Assert.That(renderer.sharedMaterial, Is.EqualTo(variant));

            variant.SetColor("_BaseColor", Color.magenta);
            EditorUtility.SetDirty(variant);
            AssetDatabase.SaveAssetIfDirty(variant);

            Assert.That(ApplyTo(variant), Is.EqualTo(copy), "同じ写しを使い続けます。");
            Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.magenta));
        }

        [Test]
        public void 編集できない元の写しに加えた変更は_標準へ戻して切り替え直しても残る()
        {
            Material builtIn = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
            OmniShaderCatalogResolver.SetPairForTests(builtIn.shader, m_Target);
            Renderer renderer = CreateRenderer(builtIn);
            Material copy = ApplyTo(builtIn);
            copy.SetColor("_BaseColor", Color.magenta);
            EditorUtility.SetDirty(copy);
            AssetDatabase.SaveAssetIfDirty(copy);
            Assert.That(Service.Revert(new[] { builtIn }, dryRun: false).Succeeded, Is.True);
            Assert.That(renderer.sharedMaterial, Is.EqualTo(builtIn));

            Assert.That(ApplyTo(builtIn), Is.EqualTo(copy));
            Assert.That(copy.GetColor("_BaseColor"), Is.EqualTo(Color.magenta));
        }

        [Test]
        public void 写しの描画順とキーワードとタグは_元と同じ()
        {
            Material variant = CreateVariant("State");
            // URP は、透明の設定と合わない描画順とキーワードを保存のときに直すので、設定から決めさせます。
            variant.SetFloat("_Surface", 1f);
            variant.SetFloat("_QueueOffset", 7f);
            variant.SetOverrideTag("OmniCopyTest", "x");
            AssetDatabase.SaveAssetIfDirty(variant);
            Assert.That(variant.renderQueue, Is.EqualTo(3007));
            Assert.That(variant.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"), Is.True);

            Material copy = ApplyTo(variant);

            Assert.That(copy.renderQueue, Is.EqualTo(3007));
            Assert.That(copy.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"), Is.True);
            Assert.That(copy.GetTag("RenderType", false), Is.EqualTo("Transparent"));
            Assert.That(copy.GetTag("OmniCopyTest", false), Is.EqualTo("x"));
        }

        [Test]
        public void 対数用でなくなった写しは_参照を元へ戻してから片づける()
        {
            Material variant = CreateVariant("Broken");
            Renderer renderer = CreateRenderer(variant);
            Material copy = ApplyTo(variant);
            string path = AssetDatabase.GetAssetPath(copy);
            copy.shader = Shader.Find("Unlit/Color");
            var details = new List<string>();

            Assert.That(Service.ReconcileCopies(new[] { variant }, Scope.LoadedScenes, details), Is.EqualTo(1));

            Assert.That(renderer.sharedMaterial, Is.EqualTo(variant));
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>(path) == null, Is.True);
            Assert.That(string.Join("\n", details), Does.Contain(AssetDatabase.GetAssetPath(variant)));
        }

        [Test]
        public void 元の材質が消えていたら_写しの名前を示して_変更の前に止まる()
        {
            Material variant = CreateVariant("Gone");
            Renderer renderer = CreateRenderer(variant);
            Material copy = ApplyTo(variant);
            AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(variant));

            Assert.That(Service.ReconcileCopies(Service.CollectLoadedSceneMaterials(), Scope.LoadedScenes, null), Is.Zero);
            Service.Result result = Service.RevertLoadedScenes(dryRun: false);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Reason, Does.Contain(AssetDatabase.GetAssetPath(copy)));
            Assert.That(renderer.sharedMaterial, Is.EqualTo(copy));
        }

        [Test]
        public void 診断表示の理由は_写しから読める()
        {
            var original = new Material(Shader.Find("Legacy Shaders/Diffuse"));
            AssetDatabase.CreateAsset(original, Folder + "/Unsupported.mat");
            CreateRenderer(original);
            Service.Plan plan = Service.Analyze(new[] { original });
            string reason = plan.DiagnosticItems[0].FailureReason;
            Assert.That(Service.Apply(plan).Succeeded, Is.True);

            Assert.That(Service.TryGetManagedDiagnostic(original, out Material copy, out Shader shader, out string stored), Is.True);
            Assert.That(shader, Is.EqualTo(original.shader));
            Assert.That(stored, Is.EqualTo(reason).And.Not.Empty);
            AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(copy), ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            Assert.That(Service.TryGetDiagnosticReplacement(copy, out Material source, out _, out stored), Is.True);
            Assert.That(source, Is.EqualTo(original));
            Assert.That(stored, Is.EqualTo(reason));
        }

        private static Material ApplyTo(Material original)
        {
            Service.Plan plan = Service.Analyze(new[] { original });
            Assert.That(plan.BuiltInItems, Has.Count.EqualTo(1), string.Join("\n", plan.Issues));
            Service.Result applied = Service.Apply(plan);
            Assert.That(applied.Succeeded, Is.True, applied.Reason);
            Material copy = OmniMaterialCopies.Find(OmniMaterialCopies.Kind.Radial, original);
            Assert.That(copy, Is.Not.Null);
            return copy;
        }

        private Material CreateVariant(string name)
        {
            var parent = new Material(m_Source);
            AssetDatabase.CreateAsset(parent, Folder + "/" + name + "Parent.mat");
            var variant = new Material(parent) { parent = parent };
            AssetDatabase.CreateAsset(variant, Folder + "/" + name + ".mat");
            Assert.That(variant.isVariant, Is.True);
            return variant;
        }

        private static Renderer CreateRenderer(Material material)
        {
            var renderer = GameObject.CreatePrimitive(PrimitiveType.Cube).GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }
    }
}
