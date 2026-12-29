using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.VFX;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 対数用の VFX の写しへの差し替えで、画面では写しを使い、Scene と Prefab のファイルには元の VFX だけが残ることを確かめます。
    /// </summary>
    public sealed class OmniVfxCopySwitchTests
    {
        private const string Folder = "Assets/__OmniVfxCopySwitchTests";
        private const string CopyFolder = "Assets/Radial/Project/__OmniVfxCopySwitchTests";
        private const string Samples = "Assets/Developer/Verification/Core/Generated/VFX/";
        private const string ScenePath = Folder + "/Scene.unity";
        private const string PrefabPath = Folder + "/Effect.prefab";

        private string m_Source, m_Other;
        private string[] m_CopyGuids;

        [SetUp]
        public void SetUp()
        {
            CleanUp();
            AssetDatabase.CreateFolder("Assets", "__OmniVfxCopySwitchTests");
            m_Source = CopySample("VFX_Quad.vfx", "Source");
            m_Other = CopySample("VFX_Mesh.vfx", "Other");
            Assert.That(OmniVfxCopyBuilder.TryBuild(new[] { m_Source, m_Other }, out Dictionary<string, string> failures), Is.True,
                string.Join("\n", failures.Values));
            m_CopyGuids = new[] { m_Source, m_Other }.Select(path => OmniVfxCopyLedger.GetCopyGuid(AssetDatabase.AssetPathToGUID(path))).ToArray();
        }

        [TearDown]
        public void CleanUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            foreach (string folder in new[] { Folder, CopyFolder })
            {
                if (!Directory.Exists(folder)) continue;
                FileUtil.DeleteFileOrDirectory(folder);
                FileUtil.DeleteFileOrDirectory(folder + ".meta");
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private static string CopySample(string sample, string name)
        {
            string path = Folder + "/" + name + ".vfx";
            Assert.That(AssetDatabase.CopyAsset(Samples + sample, path), Is.True, sample);
            return path;
        }

        private static VisualEffectAsset Load(string path) => AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);

        private static VisualEffectAsset Copy(string source) => Load(OmniVfxCopyLedger.GetCopyPath(source));

        private static VisualEffect Create(string name, string asset)
        {
            var effect = new GameObject(name).AddComponent<VisualEffect>();
            effect.visualEffectAsset = Load(asset);
            effect.startSeed = 7;
            effect.resetSeedOnPlay = false;
            return effect;
        }

        private static VisualEffect Find(string name) => UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Include)
            .Single(effect => effect.name == name);

        private GameObject CreatePrefab(string asset)
        {
            VisualEffect temporary = Create("Temporary", asset);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(temporary.gameObject, PrefabPath);
            UnityEngine.Object.DestroyImmediate(temporary.gameObject);
            return prefab;
        }

        private static VisualEffect Instantiate(GameObject prefab, string name)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = name;
            return instance.GetComponent<VisualEffect>();
        }

        private static void Save()
        {
            Scene scene = SceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            Assert.That(EditorSceneManager.SaveScene(scene, ScenePath), Is.True);
        }

        // 開き直して保存すると Unity が書き足す行があるので、それを済ませた中身を基準にします。
        private static byte[] SaveBasis()
        {
            Save();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Save();
            return File.ReadAllBytes(ScenePath);
        }

        private void AssertNoCopies(string path)
        {
            string text = File.ReadAllText(path);
            foreach (string guid in m_CopyGuids) StringAssert.DoesNotContain(guid, text, path);
        }

        private static string[] AssetOverrides(VisualEffect effect) =>
            (PrefabUtility.GetPropertyModifications(effect.gameObject) ?? Array.Empty<PropertyModification>())
                .Where(change => change.propertyPath == "m_Asset").Select(change => AssetDatabase.GetAssetPath(change.objectReference)).ToArray();

        [Test]
        public void 保存したSceneのファイルは差し替え前とバイトまで同じ()
        {
            Create("Plain", m_Source);
            Create("Inactive", m_Other).gameObject.SetActive(false);
            Create("Shadow", m_Source).GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.On;
            Instantiate(CreatePrefab(m_Source), "Instance");
            byte[] basis = SaveBasis();
            string[] names = { "Plain", "Inactive", "Shadow", "Instance" };

            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.EqualTo(4));

            Assert.That(SceneManager.GetActiveScene().isDirty, Is.False, "差し替えだけで未保存になりました");
            foreach (string name in names)
                Assert.That(OmniVfxCopyLedger.IsCopyPath(AssetDatabase.GetAssetPath(Find(name).visualEffectAsset)), Is.True, name);
            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.Zero);
            for (int count = 0; count < 2; count++)
            {
                Save();
                Assert.That(File.ReadAllBytes(ScenePath), Is.EqualTo(basis), "保存 " + (count + 1) + " 回目");
                foreach (string name in names)
                    Assert.That(OmniVfxCopyLedger.IsCopyPath(AssetDatabase.GetAssetPath(Find(name).visualEffectAsset)), Is.True, "保存の後 " + name);
            }

            Assert.That(OmniVfxCopySwitch.RestoreLoadedScenes(), Is.EqualTo(4));
            Assert.That(Find("Plain").visualEffectAsset, Is.EqualTo(Load(m_Source)));
            Assert.That(Find("Inactive").visualEffectAsset, Is.EqualTo(Load(m_Other)));
            Save();
            Assert.That(File.ReadAllBytes(ScenePath), Is.EqualTo(basis), "元へ戻した後");
        }

        [Test]
        public void 入れ子のPrefabにVFXが複数あっても写しは残らない()
        {
            GameObject inner = CreatePrefab(m_Source);
            var root = new GameObject("Root");
            for (int index = 0; index < 4; index++) Instantiate(inner, "Nested" + index).transform.SetParent(root.transform);
            Create("Own", m_Other).transform.SetParent(root.transform);
            const string outerPath = Folder + "/Outer.prefab";
            GameObject outer = PrefabUtility.SaveAsPrefabAsset(root, outerPath);
            UnityEngine.Object.DestroyImmediate(root);
            for (int index = 0; index < 2; index++) PrefabUtility.InstantiatePrefab(outer);
            byte[] basis = SaveBasis();

            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.EqualTo(10));
            // 切り替えの処理は、保存の前に Prefab の実体の変更を記録することがあります。
            foreach (VisualEffect effect in UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Include))
                PrefabUtility.RecordPrefabInstancePropertyModifications(effect);
            Save();

            AssertNoCopies(ScenePath);
            Assert.That(File.ReadAllBytes(ScenePath), Is.EqualTo(basis));
            Assert.That(OmniVfxCopySwitch.RestoreLoadedScenes(), Is.EqualTo(10));
            foreach (VisualEffect effect in UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Include))
                Assert.That(OmniVfxCopyLedger.IsCopyPath(AssetDatabase.GetAssetPath(effect.visualEffectAsset)), Is.False, effect.name);
        }

        [Test]
        public void 増えた上書きだけを取り消し前からの上書きは残す()
        {
            GameObject prefab = CreatePrefab(m_Source);
            Instantiate(prefab, "Instance");
            VisualEffect overridden = Instantiate(prefab, "Overridden");
            overridden.visualEffectAsset = Load(m_Other);
            PrefabUtility.RecordPrefabInstancePropertyModifications(overridden);
            SaveBasis();

            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.EqualTo(2));
            Save();
            AssertNoCopies(ScenePath);
            Assert.That(OmniVfxCopySwitch.RestoreLoadedScenes(), Is.EqualTo(2));

            Assert.That(AssetOverrides(Find("Instance")), Is.Empty);
            Assert.That(AssetOverrides(Find("Overridden")), Is.EqualTo(new[] { m_Other }));
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Assert.That(AssetOverrides(Find("Instance")), Is.Empty);
            Assert.That(AssetOverrides(Find("Overridden")), Is.EqualTo(new[] { m_Other }));
        }

        [Test]
        public void 影の設定を保ち表示中に変えた値も残す()
        {
            foreach (ShadowCastingMode mode in new[] { ShadowCastingMode.Off, ShadowCastingMode.On, ShadowCastingMode.TwoSided })
                Create("Shadow" + mode, m_Source).GetComponent<Renderer>().shadowCastingMode = mode;
            Instantiate(CreatePrefab(m_Source), "Instance");
            Save();

            OmniVfxCopySwitch.ApplyLoadedScenes();
            foreach (ShadowCastingMode mode in new[] { ShadowCastingMode.Off, ShadowCastingMode.On, ShadowCastingMode.TwoSided })
                Assert.That(Find("Shadow" + mode).GetComponent<Renderer>().shadowCastingMode, Is.EqualTo(mode));
            Renderer instance = Find("Instance").GetComponent<Renderer>();
            ShadowCastingMode changed = instance.shadowCastingMode == ShadowCastingMode.TwoSided ? ShadowCastingMode.On : ShadowCastingMode.TwoSided;
            instance.shadowCastingMode = changed;
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
            Save();
            OmniVfxCopySwitch.RestoreLoadedScenes();

            Assert.That(Find("Instance").GetComponent<Renderer>().shadowCastingMode, Is.EqualTo(changed));
            foreach (ShadowCastingMode mode in new[] { ShadowCastingMode.Off, ShadowCastingMode.On, ShadowCastingMode.TwoSided })
                Assert.That(Find("Shadow" + mode).GetComponent<Renderer>().shadowCastingMode, Is.EqualTo(mode));
            // 開き直した後の値は確かめません。Omni が無くても、Unity が Prefab の値へ戻すためです。
            StringAssert.IsMatch("propertyPath: m_CastShadows\\r?\\n\\s+value: " + (int)changed, File.ReadAllText(ScenePath));
        }

        [Test]
        public void 写しが無いか古いVFXは替えない()
        {
            string missing = CopySample("VFX_Quad.vfx", "Missing");
            Create("Missing", missing);
            VisualEffect stale = Create("Stale", m_Source);
            string text = File.ReadAllText(m_Source), edited = new Regex("m_UIPosition: \\{x: [^,]+,").Replace(text, "m_UIPosition: {x: 12345,", 1);
            Assert.That(edited, Is.Not.EqualTo(text));
            File.WriteAllText(m_Source, edited, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(m_Source, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);

            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.Zero);

            Assert.That(OmniVfxCopyBuilder.TryBuild(new[] { m_Source }, out _), Is.True);
            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.EqualTo(1));
            Assert.That(stale.visualEffectAsset, Is.EqualTo(Copy(m_Source)));
        }

        [Test]
        public void 表示中に写しが消えても元のVFXへ戻せる()
        {
            VisualEffect effect = Create("Plain", m_Source);
            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.EqualTo(1));
            Assert.That(AssetDatabase.DeleteAsset(OmniVfxCopyLedger.GetCopyPath(m_Source)), Is.True);

            Save();

            AssertNoCopies(ScenePath);
            Assert.That(effect.visualEffectAsset, Is.EqualTo(Load(m_Source)));
        }

        [Test]
        public void 表示中にPrefabへ適用しても元のVFXが残る()
        {
            VisualEffect effect = Instantiate(CreatePrefab(m_Source), "Instance");
            SaveBasis();
            effect = Find("Instance");
            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.EqualTo(1));
            effect.startSeed = 99;
            PrefabUtility.RecordPrefabInstancePropertyModifications(effect);

            PrefabUtility.ApplyPrefabInstance(effect.gameObject, InteractionMode.AutomatedAction);

            AssertNoCopies(PrefabPath);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath).GetComponent<VisualEffect>();
            Assert.That(prefab.visualEffectAsset, Is.EqualTo(Load(m_Source)));
            Assert.That(prefab.startSeed, Is.EqualTo(99u), "利用者が変えた値");
            OmniVfxCopySwitch.ApplyLoadedScenes();
            Assert.That(Find("Instance").visualEffectAsset, Is.EqualTo(Copy(m_Source)));
            Save();
            AssertNoCopies(ScenePath);
        }

        [Test]
        public void ファイルの文字は選んだ写しだけを書き直す()
        {
            string source = AssetDatabase.AssetPathToGUID(m_Source), other = m_CopyGuids[1];
            string text = "  m_Asset: {fileID: 8926484042661614526, guid: " + m_CopyGuids[0] + ", type: 3}\n" +
                "      propertyPath: m_Effect\n      objectReference: {fileID: 8926484042661614526, guid: " + m_CopyGuids[0] + ",\n        type: 3}\n" +
                "  m_Other: {fileID: 8926484042661614526, guid: " + other + ", type: 3}\n  m_Name: " + m_CopyGuids[0] + "\n";

            string replaced = OmniVfxCopyReferences.ReplaceCopies(text, guid => guid != other);

            Assert.That(Regex.Matches(replaced, "guid: " + source).Count, Is.EqualTo(2));
            StringAssert.Contains("guid: " + other, replaced);
            StringAssert.Contains("m_Name: " + m_CopyGuids[0], replaced);
        }

        [Test]
        public void 写しを使う物から新しいPrefabを作っても元のVFXが入る()
        {
            // Scene の部品とつながらない保存です（貼り付けや Play 中の保存と同じ道筋）。
            CreatePrefab(OmniVfxCopyLedger.GetCopyPath(m_Source));

            AssertNoCopies(PrefabPath);
            Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath).GetComponent<VisualEffect>().visualEffectAsset,
                Is.EqualTo(Load(m_Source)));
        }

        [Test]
        public void Prefabの編集画面へ貼り付けた写しは保存の前に元へ戻る()
        {
            CreatePrefab(m_Source);
            GameObject root = Create("Root", OmniVfxCopyLedger.GetCopyPath(m_Source)).gameObject;
            var fields = new GameObject("Fields").AddComponent<OmniVfxCopyTable>();
            fields.transform.SetParent(root.transform);
            fields.SetPairs(new[] { Copy(m_Other) }, new[] { Copy(m_Other) });

            Assert.That(OmniVfxCopyReferences.RestoreForSave(root, PrefabPath), Is.EqualTo(3));

            Assert.That(root.GetComponent<VisualEffect>().visualEffectAsset, Is.EqualTo(Load(m_Source)));
            Assert.That(fields.TryGetCopy(Load(m_Other), out VisualEffectAsset field) && field == Load(m_Other), Is.True);
        }

        [Test]
        public void ラベルを付けたPrefabの写しは保存しても残る()
        {
            AssetDatabase.SetLabels(CreatePrefab(m_Source), new[] { OmniVfxCopyReferences.KeepLabel });

            CreatePrefab(OmniVfxCopyLedger.GetCopyPath(m_Source));

            StringAssert.Contains(m_CopyGuids[0], File.ReadAllText(PrefabPath));
        }

        [Test]
        public void 前からあるPrefabの写しには触らない()
        {
            string copyPath = OmniVfxCopyLedger.GetCopyPath(m_Source);
            CreatePrefab(m_Source);
            // git などで外から入ったファイルの代わりです。
            File.WriteAllText(PrefabPath, File.ReadAllText(PrefabPath).Replace(AssetDatabase.AssetPathToGUID(m_Source), m_CopyGuids[0]),
                new UTF8Encoding(false));
            AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceUpdate);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(prefab.GetComponent<VisualEffect>().visualEffectAsset, Is.EqualTo(Load(copyPath)));
            prefab.GetComponent<VisualEffect>().startSeed = 99;
            PrefabUtility.SavePrefabAsset(prefab);
            StringAssert.Contains(m_CopyGuids[0], File.ReadAllText(PrefabPath), "別の値を変えた保存の後");
            Instantiate(prefab, "Instance");
            byte[] saved = File.ReadAllBytes(PrefabPath), basis = SaveBasis();

            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.Zero);
            Save();
            Assert.That(OmniVfxCopySwitch.RestoreLoadedScenes(), Is.Zero);

            Assert.That(File.ReadAllBytes(ScenePath), Is.EqualTo(basis));
            Assert.That(File.ReadAllBytes(PrefabPath), Is.EqualTo(saved));
            Assert.That(Find("Instance").visualEffectAsset, Is.EqualTo(Load(copyPath)));
        }

        [Test]
        public void プレビュー中に保存しても写しは残らず増えた上書きは後で消える()
        {
            GameObject prefab = CreatePrefab(m_Source);
            foreach (string name in new[] { "First", "Second" }) Instantiate(prefab, name);
            Create("Plain", m_Other);
            SaveBasis();
            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.EqualTo(3));

            AnimationMode.StartAnimationMode();
            try { Save(); }
            finally { AnimationMode.StopAnimationMode(); }

            AssertNoCopies(ScenePath);
            Assert.That(Find("First").visualEffectAsset, Is.EqualTo(Copy(m_Source)), "保存の後は、また写しになります");
            Assert.That(OmniVfxCopySwitch.RestoreLoadedScenes(), Is.EqualTo(3));
            Assert.That(AssetOverrides(Find("First")), Is.Empty);
            Assert.That(AssetOverrides(Find("Second")), Is.Empty);
        }

        [UnityTest]
        public IEnumerator 編集中に部品の欄へ貼り付けた写しは保存の前に元へ戻る()
        {
            var holder = new GameObject("Holder").AddComponent<OmniVfxCopyTable>();
            Save();
            Undo.RecordObject(holder, "paste");
            holder.SetPairs(new[] { Copy(m_Other) }, new[] { Copy(m_Other) });
            Undo.FlushUndoRecordObjects();
            yield return null;
            yield return null;

            Save();

            AssertNoCopies(ScenePath);
            Assert.That(holder.TryGetCopy(Load(m_Other), out _), Is.True);
        }

        [Test]
        public void 元のVFXが無い間に保存したSceneは閉じた後に元の参照へ戻る()
        {
            Create("Plain", m_Source);
            Save();
            string sourceGuid = AssetDatabase.AssetPathToGUID(m_Source);
            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.EqualTo(1));
            Assert.That(AssetDatabase.DeleteAsset(m_Source), Is.True);
            LogAssert.Expect(LogType.Warning, new Regex("Omni VFX"));

            Save();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            OmniVfxCopyReferences.RepairClosedScenes();

            AssertNoCopies(ScenePath);
            StringAssert.Contains(sourceGuid, File.ReadAllText(ScenePath));
        }

        [Test]
        public void 表示の記録を失った後に写しが消えても元のVFXへ戻せる()
        {
            VisualEffect effect = Create("Plain", m_Source);
            Assert.That(OmniVfxCopySwitch.ApplyLoadedScenes(), Is.EqualTo(1));
            // スクリプトの再読み込みの代わりです。
            ((IDictionary)typeof(OmniVfxCopySwitch).GetField("s_Switched", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)).Clear();
            Assert.That(AssetDatabase.DeleteAsset(OmniVfxCopyLedger.GetCopyPath(m_Source)), Is.True);

            Save();

            AssertNoCopies(ScenePath);
            Assert.That(effect.visualEffectAsset, Is.EqualTo(Load(m_Source)));
        }

        [Test]
        public void 差し替えの前後の変更をUndoできる()
        {
            Create("Plain", m_Source);
            byte[] basis = SaveBasis();
            VisualEffect effect = Find("Plain");

            // 表示中の変更です。
            OmniVfxCopySwitch.ApplyLoadedScenes();
            ChangeSeed(effect, 99);
            Undo.PerformUndo();
            Assert.That(effect.startSeed, Is.EqualTo(7u));
            Assert.That(effect.visualEffectAsset, Is.EqualTo(Copy(m_Source)));

            // 差し替える前の変更です。
            OmniVfxCopySwitch.RestoreLoadedScenes();
            ChangeSeed(effect, 55);
            OmniVfxCopySwitch.ApplyLoadedScenes();
            Undo.PerformUndo();
            Assert.That(effect.startSeed, Is.EqualTo(7u));
            OmniVfxCopySwitch.ApplyLoadedScenes();
            Assert.That(effect.visualEffectAsset, Is.EqualTo(Copy(m_Source)));

            Save();
            Assert.That(File.ReadAllBytes(ScenePath), Is.EqualTo(basis));
        }

        private static void ChangeSeed(VisualEffect effect, uint seed)
        {
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(effect, "seed");
            effect.startSeed = seed;
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
        }

        [Test]
        public void 対数のSceneを開いた直後に写しになる()
        {
            Create("Plain", m_Source);
            new GameObject("Camera", typeof(Camera)).AddComponent<RadialCamera>();
            Save();
            AssertNoCopies(ScenePath);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            Assert.That(Find("Plain").visualEffectAsset, Is.EqualTo(Copy(m_Source)));
        }

        /// <summary>
        /// Unity は URP の設定の差し替えを、次に資産を取り込むときに VFX へ伝えます。切替の途中で伝わると写しの検査の印が外れます。
        /// </summary>
        [Test]
        public void URPの設定を替えた直後でも対数へ切り替えられる()
        {
            const string otherPipeline =
                "Assets/Developer/Verification/Core/Generated/BasicExamples/RealtimeLightingExamplesURP_Depth_24_Stencil_8.asset";
            RenderPipelineAsset before = QualitySettings.renderPipeline;
            RenderPipelineAsset other = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(otherPipeline);
            Assert.That(other, Is.Not.Null.And.Not.EqualTo(GraphicsSettings.currentRenderPipeline));
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, Folder + "/Lit.mat");
            Create("Plain", m_Source);
            GameObject.CreatePrimitive(PrimitiveType.Cube).GetComponent<Renderer>().sharedMaterial = material;
            new GameObject("Camera", typeof(Camera));
            Save();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Assert.That(RadialVfxBackend.GenerateForLoadedScenes(out string error), Is.True, error);
            Hash128 hash = AssetDatabase.GetAssetDependencyHash(OmniVfxCopyLedger.GetCopyPath(m_Source));
            try
            {
                QualitySettings.renderPipeline = other;

                RadialRenderingSwitch.RadialRenderingSwitchResult result =
                    RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);

                Assert.That(AssetDatabase.GetAssetDependencyHash(OmniVfxCopyLedger.GetCopyPath(m_Source)), Is.Not.EqualTo(hash),
                    "切替の途中で URP の設定が VFX へ伝わっていないので、この試験の条件になっていません");
                Assert.That(result.Succeeded, Is.True, result.Reason);
                Assert.That(Find("Plain").visualEffectAsset, Is.EqualTo(Copy(m_Source)));
            }
            finally
            {
                QualitySettings.renderPipeline = before;
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);
            }
        }

        [Test]
        public void 処理後のSceneは欄の参照まで写しになり対応表が入る()
        {
            // Prefab は元の VFX を使い、Scene に直接置くのは別の VFX だけにします。
            GameObject prefab = CreatePrefab(m_Source);
            VisualEffect effect = Create("Plain", m_Other);
            effect.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.TwoSided;
            effect.gameObject.SetActive(false);
            // VFX の欄を持つ部品の代わりです。
            var holder = new GameObject("Holder").AddComponent<OmniVfxCopyTable>();
            holder.SetPairs(new[] { Load(m_Other) }, new[] { Load(m_Other) });
            // Prefab の欄を持つ部品の代わりです。
            new GameObject("Spawner").AddComponent<PositionConstraint>()
                .AddSource(new ConstraintSource { sourceTransform = prefab.transform, weight = 1f });

            int replaced = OmniVfxSceneProcessor.Process(SceneManager.GetActiveScene(), true, out SortedDictionary<string, string> unusable);

            Assert.That(unusable, Is.Empty);
            Assert.That(replaced, Is.EqualTo(3));
            Assert.That(effect.visualEffectAsset, Is.EqualTo(Copy(m_Other)));
            Assert.That(effect.GetComponent<Renderer>().shadowCastingMode, Is.EqualTo(ShadowCastingMode.TwoSided));
            Assert.That(holder.TryGetCopy(Copy(m_Other), out VisualEffectAsset field) && field == Copy(m_Other), Is.True);
            OmniVfxCopyTable table = UnityEngine.Object.FindObjectsByType<OmniVfxCopyTable>(FindObjectsInactive.Include)
                .Single(item => item != holder);
            Assert.That(table.TryGetCopy(Load(m_Source), out VisualEffectAsset copy) && copy == Copy(m_Source), Is.True);
            Assert.That(table.TryGetCopy(Load(m_Other), out _), Is.False, "Scene が直接使うだけの VFX は表に要りません");
            AssertNoCopies(PrefabPath);
        }

        [Test]
        public void PlayではRadialCameraが後から作られる場合も写しになる()
        {
            VisualEffect effect = Create("Plain", m_Source);

            new OmniVfxSceneProcessor().OnProcessScene(SceneManager.GetActiveScene(), null);

            Assert.That(effect.visualEffectAsset, Is.EqualTo(Copy(m_Source)));
        }

        [Test]
        public void 使える写しの無いVFXは名前と理由を返しPlayでは警告する()
        {
            string missing = CopySample("VFX_Quad.vfx", "Missing");
            VisualEffect effect = Create("Missing", missing);

            Assert.That(OmniVfxSceneProcessor.Process(SceneManager.GetActiveScene(), true, out SortedDictionary<string, string> unusable), Is.Zero);
            Assert.That(unusable.Keys, Is.EqualTo(new[] { missing }));
            Assert.That(unusable[missing], Is.Not.Empty);
            Assert.That(effect.visualEffectAsset, Is.EqualTo(Load(missing)));

            new GameObject("Camera", typeof(Camera)).AddComponent<RadialCamera>();
            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape(missing)));
            new OmniVfxSceneProcessor().OnProcessScene(SceneManager.GetActiveScene(), null);
        }

        private void SaveSceneForBundle(out string missing, out string resource)
        {
            missing = CopySample("VFX_Quad.vfx", "Missing");
            Create("Missing", missing);
            Create("Ready", m_Source);
            AssetDatabase.CreateFolder(Folder, "Resources");
            resource = CopySample("VFX_Mesh.vfx", "Resources/OmniVfxBundleTestOnly");
            Save();
        }

        [Test]
        public void 対数を使わないSceneのAssetBundleは替えられるものだけを替えて止めない()
        {
            SaveSceneForBundle(out string missing, out string resource);
            Assert.That(OmniVfxCopyBuilder.TryBuild(new[] { resource }, out Dictionary<string, string> failures), Is.True,
                string.Join("\n", failures.Values));
            Scene scene = SceneManager.GetActiveScene();

            OmniVfxSceneProcessor.ProcessBuild(scene, false, false);

            Assert.That(Find("Ready").visualEffectAsset, Is.EqualTo(Copy(m_Source)));
            Assert.That(Find("Missing").visualEffectAsset, Is.EqualTo(Load(missing)));
            Assert.That(UnityEngine.Object.FindObjectsByType<OmniVfxCopyTable>(FindObjectsInactive.Include), Is.Empty,
                "Resources は AssetBundle に入らないので、表も要りません");
            OmniVfxSceneProcessor.Process(scene, true, out _);
            Assert.That(UnityEngine.Object.FindObjectsByType<OmniVfxCopyTable>(FindObjectsInactive.Include), Has.Length.EqualTo(1),
                "Player では Resources の表が要ります");
        }

        [Test]
        public void 対数のSceneのAssetBundleは写しが無ければ止めて直し方を出す()
        {
            new GameObject("Camera", typeof(Camera)).AddComponent<RadialCamera>();
            SaveSceneForBundle(out string missing, out string resource);
            Scene scene = SceneManager.GetActiveScene();
            Assert.That(OmniBuildRadialScope.UsesRadial(scene), Is.True);

            string message = Assert.Throws<BuildFailedException>(
                () => RadialVfxBuildValidator.ValidateScene(scene, Array.Empty<string>(), true)).Message;
            StringAssert.Contains(missing, message);
            StringAssert.Contains("Prepare(new[] { \"" + ScenePath + "\" })", message);
            message = Assert.Throws<BuildFailedException>(() => OmniVfxSceneProcessor.ProcessBuild(scene, false, true)).Message;
            StringAssert.Contains(missing, message);
            StringAssert.DoesNotContain(resource, message);
        }

        /// <summary>ビルドの Scene の処理に、Unity が渡した値を控えます。</summary>
        private sealed class BuildProbe : IProcessSceneWithReport
        {
            public static BuildType? Seen;
            public static bool UsesRadial;

            public int callbackOrder => 0;

            public void OnProcessScene(Scene scene, BuildReport report)
            {
                if (report == null || scene.path != ScenePath) return;
                Seen = report.summary.buildType;
                UsesRadial = OmniBuildRadialScope.UsesRadial(report, scene);
            }
        }

        [Test, Timeout(900000)]
        public void 標準だけのSceneを実際にAssetBundleにしてもVFXの検査は止めない()
        {
            SaveSceneForBundle(out string missing, out string resource);
            const string output = "Temp/OmniVfxBundleTest";
            var errors = new List<string>();
            void Collect(string message, string stackTrace, LogType type)
            {
                if (type != LogType.Log && type != LogType.Warning) errors.Add(message);
            }

            bool ignored = LogAssert.ignoreFailingMessages;
            BuildProbe.Seen = null;
            Omni.Editor.Build.OmniRadialBuildPreparation.RegisterRadialModeProbe(() => false);
            Application.logMessageReceived += Collect;
            // VFX と関係の無い検査が止めることもあるので、下で VFX の分だけを見ます。
            LogAssert.ignoreFailingMessages = true;
            try
            {
                Directory.CreateDirectory(output);
                BuildPipeline.BuildAssetBundles(
                    output,
                    new[] { new AssetBundleBuild { assetBundleName = "omnivfxscene", assetNames = new[] { ScenePath } } },
                    BuildAssetBundleOptions.UncompressedAssetBundle | BuildAssetBundleOptions.ForceRebuildAssetBundle,
                    EditorUserBuildSettings.activeBuildTarget);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = ignored;
                Application.logMessageReceived -= Collect;
                Omni.Editor.Build.OmniRadialBuildPreparation.RegisterRadialModeProbe(() => OmniRenderingModeSettings.AutoApplyActive);
                FileUtil.DeleteFileOrDirectory(output);
            }

            if (errors.Count > 0) TestContext.WriteLine("ビルド中のエラー:\n" + string.Join("\n", errors));
            Assert.That(BuildProbe.Seen, Is.EqualTo(BuildType.AssetBundle));
            Assert.That(BuildProbe.UsesRadial, Is.False);
            Assert.That(errors.Where(message => message.Contains(missing) || message.Contains(resource)), Is.Empty);
        }

        [Test]
        public void Prefabから受け継いだだけの欄の写しは戻さない()
        {
            // VFX の欄を持つ部品の代わりです。ラベルを付けた Prefab に、写しを指定しておきます。
            string holderPath = Folder + "/Holder.prefab";
            var original = new GameObject("Holder");
            var fields = original.AddComponent<OmniVfxCopyTable>();
            fields.SetPairs(new[] { Load(m_Source) }, new[] { Load(m_Source) });
            AssetDatabase.SetLabels(PrefabUtility.SaveAsPrefabAsset(original, holderPath), new[] { OmniVfxCopyReferences.KeepLabel });
            fields.SetPairs(new[] { Copy(m_Source) }, new[] { Copy(m_Source) });
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(original, holderPath);
            Assert.That(prefab.GetComponent<OmniVfxCopyTable>().TryGetCopy(Copy(m_Source), out _), Is.True);
            var root = new GameObject("Root");
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);

            Assert.That(OmniVfxCopyReferences.RestoreForSave(instance, Folder + "/Variant.prefab"), Is.Zero, "Variant");
            instance.transform.SetParent(root.transform);
            Assert.That(OmniVfxCopyReferences.RestoreForSave(root, Folder + "/Nested.prefab"), Is.Zero, "入れ子");
            Assert.That(PrefabUtility.GetPropertyModifications(instance).Any(change =>
                change.propertyPath.StartsWith("m_Sources", StringComparison.Ordinal) ||
                change.propertyPath.StartsWith("m_Copies", StringComparison.Ordinal)), Is.False, "上書きが増えました");

            // 実体の欄へ直接入れた写しは、元の VFX へ戻します。
            var table = instance.GetComponent<OmniVfxCopyTable>();
            table.SetPairs(new[] { Copy(m_Other) }, new[] { Copy(m_Other) });
            PrefabUtility.RecordPrefabInstancePropertyModifications(table);
            Assert.That(OmniVfxCopyReferences.RestoreForSave(root, Folder + "/Nested.prefab"), Is.EqualTo(2));
            Assert.That(table.TryGetCopy(Load(m_Other), out VisualEffectAsset restored) && restored == Load(m_Other), Is.True);
        }

        [Test]
        public void 利用者のScene処理より後で替える()
        {
            Assert.That(new OmniVfxSceneProcessor().callbackOrder, Is.GreaterThan(10000));
        }

        [Serializable]
        private sealed class Node
        {
            [SerializeReference] public Node next;
            public VisualEffectAsset effect;
        }

        private sealed class Graph : ScriptableObject
        {
            [SerializeReference] public Node first;
            [SerializeReference] public Node shared;
        }

        [Test, Timeout(60000)]
        public void 輪になった参照があっても終わり全部を1回だけ替える()
        {
            var graph = ScriptableObject.CreateInstance<Graph>();
            try
            {
                var second = new Node { effect = Load(m_Source) };
                graph.first = new Node { effect = Load(m_Source), next = second };
                second.next = graph.first;
                graph.shared = second;

                int replaced = OmniVfxSceneProcessor.ReplaceReferences(graph, Copy, null);

                Assert.That(replaced, Is.EqualTo(2));
                Assert.That(graph.first.effect, Is.EqualTo(Copy(m_Source)));
                Assert.That(graph.shared.effect, Is.EqualTo(Copy(m_Source)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }
    }
}
