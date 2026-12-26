using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 材質の切り替えがシェーダーの欄だけを替え、元のシェーダーを番号から逆算して戻すことを、実際に変換した写しで確かめます。
    /// </summary>
    public sealed class OmniMaterialShaderFieldTests
    {
        private const string Folder = "Assets/__OmniMaterialShaderFieldTests";
        private const string GeneratedFolder = "Assets/Radial/User/__OmniMaterialShaderFieldTests";
        private const string Fixture = "Assets/Developer/Tests/Fixtures/CustomShaders/A_CleanUnlit.shader";
        private const string RadialValue = "_RadialGlobal_";
        private OmniMaterialShaderMappingStore m_Store;

        [SetUp]
        public void SetUp()
        {
            Delete();
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(Folder));
            m_Store = ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            OmniMaterialShaderSwitchService.SetStoreForTests(m_Store);
        }

        [TearDown]
        public void TearDown()
        {
            OmniMaterialShaderSwitchService.SetStoreForTests(null);
            UnityEngine.Object.DestroyImmediate(m_Store);
            Delete();
        }

        private static void Delete()
        {
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.DeleteAsset(GeneratedFolder);
        }

        [Test]
        public void 元のシェーダーの場所と名前を変えても戻せる()
        {
            Shader source = CreateSource(out _);
            Material material = CreateMaterial(source);
            byte[] original = ReadFile(material);
            Apply(material);
            Assert.That(AssetDatabase.CreateFolder(Folder, "Moved"), Is.Not.Empty);
            Assert.That(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(source), Folder + "/Moved/Renamed.shader"), Is.Empty);

            Assert.That(OmniMaterialShaderSwitchService.IsApplied(material), Is.True);
            Revert(material);

            Assert.That(AssetDatabase.GetAssetPath(material.shader), Is.EqualTo(Folder + "/Moved/Renamed.shader"));
            Assert.That(ReadFile(material), Is.EqualTo(original));
        }

        [Test]
        public void 対数用シェーダーが消えていても戻せる()
        {
            Material material = CreateMaterial(CreateSource(out Shader copy));
            byte[] original = ReadFile(material);
            Apply(material);
            DeleteCopy(copy, material);

            Assert.That(OmniMaterialShaderSwitchService.IsApplied(material), Is.True);
            Revert(material);

            Assert.That(ReadFile(material), Is.EqualTo(original));
        }

        [Test]
        public void 対数用シェーダーを作り直せなければ元のシェーダーへ戻す()
        {
            Shader source = CreateSource(out Shader copy);
            Material material = CreateMaterial(source);
            byte[] original = ReadFile(material);
            Apply(material);
            DeleteCopy(copy, material);
            string path = AssetDatabase.GetAssetPath(source);
            File.WriteAllText(path, "Shader \"OmniTests/FieldSource\" { SubShader { Pass { Color (1,0,0,1) } } }\n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            LogAssert.Expect(LogType.Error, new Regex(@"^\[OmniShaderGen\]"));
            Assert.That(OmniMissingShaderCopies.Restore(Folder), Is.Zero);

            Assert.That(ReadFile(material), Is.EqualTo(original));
            Assert.That(AssetDatabase.GetAssetPath(material.shader), Is.EqualTo(path));
        }

        [Test]
        public void 元のシェーダーが消えていれば材質の名前を挙げて止める()
        {
            Shader source = CreateSource(out Shader copy);
            Material material = CreateMaterial(source);
            Apply(material);
            byte[] applied = ReadFile(material);
            Assert.That(AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(source)), Is.True);
            Assert.That(copy != null, Is.True, "前提: 写しは残っている");

            OmniMaterialShaderSwitchService.Result result = OmniMaterialShaderSwitchService.Revert(new[] { material }, false);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Reason, Does.Contain(AssetDatabase.GetAssetPath(material)));
            Assert.That(ReadFile(material), Is.EqualTo(applied));
        }

        [Test]
        public void 取り消しで切り替える前へ戻る()
        {
            Shader source = CreateSource(out Shader copy);
            Material material = CreateMaterial(source);
            Undo.IncrementCurrentGroup();
            Apply(material);
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();

            Undo.PerformUndo();
            Assert.That(material.shader, Is.SameAs(source));
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(material), ImportAssetOptions.ForceUpdate);
            Assert.That(material.shader, Is.SameAs(source), "保存と読み直しの後");

            Undo.PerformRedo();
            Assert.That(material.shader, Is.SameAs(copy));
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(material), ImportAssetOptions.ForceUpdate);
            Assert.That(material.shader, Is.SameAs(copy), "保存と読み直しの後");
        }

        [TestCase("\n")]
        [TestCase("\r\n")]
        public void 古い形式と改行と折り返しを変えずに戻す(string newline)
        {
            CreateSource(out _);
            string shaderGuid = AssetDatabase.AssetPathToGUID(Folder + "/Source.shader");
            string text = string.Join(newline,
                "%YAML 1.1", "%TAG !u! tag:unity3d.com,2011:", "--- !u!21 &2100000", "Material:", "  serializedVersion: 6",
                "  m_ObjectHideFlags: 0", "  m_CorrespondingSourceObject: {fileID: 0}", "  m_PrefabInstance: {fileID: 0}",
                "  m_PrefabAsset: {fileID: 0}", "  m_Name: Old", "  m_Shader: {fileID: 4800000, guid: " + shaderGuid + ",", "    type: 3}",
                "  m_ShaderKeywords: _KEYWORD_THE_SHADER_DOES_NOT_DECLARE", "  m_LightmapFlags: 4", "  m_EnableInstancingVariants: 0",
                "  m_DoubleSidedGI: 0", "  m_CustomRenderQueue: -1", "  stringTagMap: {}", "  disabledShaderPasses: []",
                "  m_SavedProperties:", "    serializedVersion: 3", "    m_TexEnvs: []", "    m_Floats:", "    - _ValueTheShaderDoesNotDeclare: 0.5",
                "    m_Colors:", "    - _BaseColor: {r: 0.25, g: 0.5, b: 0.75, a: 1}", "");
            string path = Folder + "/Old.mat";
            File.WriteAllText(path, text, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            Color color = material.GetColor("_BaseColor");

            Apply(material);
            Assert.That(material.GetColor("_BaseColor"), Is.EqualTo(color));
            Revert(material);

            Assert.That(File.ReadAllText(path), Is.EqualTo(text));
        }

        [Test]
        public void 昔の版が標準の材質に残した対数用の値は切り替えで読まれず戻した後にも残らない()
        {
            Shader source = CreateSource(out Shader copy);
            string name = Array.Find(DeclaredNames(copy), value => value.StartsWith(RadialValue, StringComparison.Ordinal) &&
                copy.GetPropertyType(copy.FindPropertyIndex(value)) == UnityEngine.Rendering.ShaderPropertyType.Float);
            Assert.That(name, Is.Not.Null, "前提: 写しは対数用の値を宣言する");
            float standard = copy.GetPropertyDefaultFloatValue(copy.FindPropertyIndex(name));
            Material material = CreateMaterial(source);
            material.renderQueue = 2345;
            var serialized = new SerializedObject(material);
            SerializedProperty floats = serialized.FindProperty("m_SavedProperties.m_Floats");
            floats.InsertArrayElementAtIndex(0);
            floats.GetArrayElementAtIndex(0).FindPropertyRelative("first").stringValue = name;
            floats.GetArrayElementAtIndex(0).FindPropertyRelative("second").floatValue = standard + 7f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            Assert.That(File.ReadAllText(AssetDatabase.GetAssetPath(material)), Does.Contain(name), "前提: 昔の値が残っている");

            Apply(material);
            Assert.That(material.GetFloat(name), Is.EqualTo(standard));
            Revert(material);

            Assert.That(File.ReadAllText(AssetDatabase.GetAssetPath(material)), Does.Not.Contain(RadialValue));
            Assert.That(material.rawRenderQueue, Is.EqualTo(2345));
        }

        /// <summary>Variant は自分のシェーダーの欄を持ち、親を替えても変わりません（Scene の参照は、写しへ差し替えます）。</summary>
        [Test]
        public void 親の材質を往復してもVariantは変わらない()
        {
            Shader source = CreateSource(out Shader copy);
            Material parent = CreateMaterial(source);
            var variant = new Material(parent) { parent = parent };
            variant.SetColor("_BaseColor", Color.red);
            AssetDatabase.CreateAsset(variant, Folder + "/Variant.mat");
            AssetDatabase.SaveAssets();
            variant = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Variant.mat");
            byte[] original = ReadFile(variant);
            Color color = variant.GetColor("_BaseColor");

            Apply(parent);
            Assert.That(parent.shader, Is.SameAs(copy));
            Revert(parent);

            Assert.That(variant.isVariant, Is.True);
            Assert.That(variant.shader, Is.SameAs(source));
            Assert.That(variant.GetColor("_BaseColor"), Is.EqualTo(color));
            Assert.That(ReadFile(variant), Is.EqualTo(original));
        }

        [Test]
        public void ほかの資産の中の材質も同じ材質のまま行き来する()
        {
            Shader source = CreateSource(out Shader copy);
            string path = Folder + "/Holder.asset";
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>(), path);
            var material = new Material(source) { name = "Inside" };
            material.SetColor("_BaseColor", Color.green);
            AssetDatabase.AddObjectToAsset(material, path);
            AssetDatabase.SaveAssets();
            EntityId id = material.GetEntityId();

            Apply(material);
            Assert.That(File.ReadAllText(path), Does.Contain(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(copy))));
            Revert(material);

            Assert.That(material.GetEntityId(), Is.EqualTo(id));
            Assert.That(material.GetColor("_BaseColor"), Is.EqualTo(Color.green));
            Assert.That(File.ReadAllText(path), Does.Not.Contain(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(copy))));
        }

        /// <summary>文字で保存しない設定の Project の材質です。欄の行が無いので、Unity に保存させます。</summary>
        [Test]
        public void 文字でない形式の材質も切り替えて戻せる()
        {
            Shader source = CreateSource(out Shader copy);
            Material material = CreateMaterial(source);
            material.SetColor("_BaseColor", Color.green);
            AssetDatabase.SaveAssets();
            string path = AssetDatabase.GetAssetPath(material), original = EditorJsonUtility.ToJson(material);
            UnityEngine.Object[] saved = UnityEditorInternal.InternalEditorUtility.LoadSerializedFileAndForget(path);
            UnityEditorInternal.InternalEditorUtility.SaveToSerializedFileAndForget(saved, path, false);
            foreach (UnityEngine.Object value in saved) UnityEngine.Object.DestroyImmediate(value);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            material = AssetDatabase.LoadAssetAtPath<Material>(path);
            Assert.That(File.ReadAllText(path), Does.Not.Contain("m_Shader:"), "前提: 文字でない形式");

            Apply(material);
            Assert.That(material.shader, Is.SameAs(copy));
            Revert(material);

            Assert.That(EditorJsonUtility.ToJson(material), Is.EqualTo(original));
        }

        [Test]
        public void 長いパスの材質も切り替えて戻せる()
        {
            Shader source = CreateSource(out _);
            string folder = new string('x', Math.Max(1, 255 - Path.GetFullPath(Folder).Length));
            Assert.That(AssetDatabase.CreateFolder(Folder, folder), Is.Not.Empty);
            string path = Folder + "/" + folder + "/MaterialWithALongName.mat";
            Assert.That(Path.GetFullPath(path).Length, Is.GreaterThanOrEqualTo(260));
            AssetDatabase.CreateAsset(new Material(source), path);
            AssetDatabase.SaveAssets();
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            byte[] original = ReadFile(material);

            Apply(material);
            Revert(material);

            Assert.That(ReadFile(material), Is.EqualTo(original));
        }

        /// <summary>URP は、名前を知らない対数用シェーダーの Pass を描画のたびに決め直し、材質を「変更あり」にします。</summary>
        [TestCase("Shaders/Lit.shader")]
        [TestCase("Shaders/Unlit.shader")]
        public void 描画しただけの材質は保存せず_編集した材質は保存する(string relative)
        {
            Material material = CreateMaterial(AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.unity.render-pipelines.universal/" + relative));
            string path = AssetDatabase.GetAssetPath(material);
            // 古い版が保存した、値の足りない材質にします。Unity が保存すると、値が書き足されます。
            File.WriteAllText(path, Regex.Replace(File.ReadAllText(path), "    - _AlphaToMask: [^\n]*\n", string.Empty));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            byte[] original = ReadFile(material);
            Apply(material);
            byte[] applied = ReadFile(material);
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube), eye = new GameObject("Eye");
            RenderTexture target = RenderTexture.GetTemporary(64, 64, 16);
            try
            {
                cube.transform.position = new Vector3(0f, 0f, 5f);
                cube.GetComponent<Renderer>().sharedMaterial = material;
                Camera camera = eye.AddComponent<Camera>();
                camera.targetTexture = target;

                camera.Render();
                Assert.That(EditorUtility.IsDirty(material), Is.True, "前提: 描画で「変更あり」になる");
                AssetDatabase.SaveAssets();
                Assert.That(ReadFile(material), Is.EqualTo(applied), "描画の後の保存");
                Revert(material);
                Assert.That(ReadFile(material), Is.EqualTo(original), "標準へ戻した後");

                Apply(material);
                camera.Render();
                material.SetFloat("_Cull", 1f);
                AssetDatabase.SaveAssets();
                Assert.That(File.ReadAllText(path), Does.Contain("- _Cull: 1"), "編集の後の保存");
                Revert(material);
                Assert.That(material.GetFloat("_Cull"), Is.EqualTo(1f));
                Assert.That(File.ReadAllText(path), Does.Not.Contain(RadialValue));
                Assert.That(material.GetShaderPassEnabled("MotionVectors"), Is.False);
                camera.targetTexture = null;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cube);
                UnityEngine.Object.DestroyImmediate(eye);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private static Shader CreateSource(out Shader copy)
        {
            string path = Folder + "/Source.shader";
            Assert.That(AssetDatabase.CopyAsset(Fixture, path), Is.True, Fixture);
            var source = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(RadialMaterialPreparationService.TryResolveRadialShader(source, true, out copy, out _, out string reason), Is.True, reason);
            Assert.That(copy, Is.Not.SameAs(source));
            return source;
        }

        private static Material CreateMaterial(Shader shader)
        {
            string path = Folder + "/Uses.mat";
            AssetDatabase.CreateAsset(new Material(shader), path);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        private static void DeleteCopy(Shader copy, Material material)
        {
            Assert.That(AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(copy)), Is.True);
            AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(material), ImportAssetOptions.ForceUpdate);
        }

        private static byte[] ReadFile(Material material) =>
            File.ReadAllBytes(UnityAssetPathResolver.GetIoPath(Path.GetFullPath(AssetDatabase.GetAssetPath(material))));

        private static string[] DeclaredNames(Shader shader)
        {
            var names = new List<string>();
            for (int index = 0; index < shader.GetPropertyCount(); index++) names.Add(shader.GetPropertyName(index));
            return names.ToArray();
        }

        private static void Apply(Material material)
        {
            OmniMaterialShaderSwitchService.Plan plan = OmniMaterialShaderSwitchService.Analyze(new[] { material });
            Assert.That(plan.Items, Has.Count.EqualTo(1), string.Join("\n", plan.Issues));
            Shader target = plan.Items[0].TargetShader;
            OmniMaterialShaderSwitchService.Result result = OmniMaterialShaderSwitchService.Apply(plan);
            Assert.That(result.Succeeded, Is.True, result.Reason);
            Assert.That(material.shader, Is.SameAs(target));
        }

        private static void Revert(Material material)
        {
            OmniMaterialShaderSwitchService.Result result = OmniMaterialShaderSwitchService.Revert(new[] { material }, false);
            Assert.That(result.Succeeded, Is.True, result.Reason);
            Assert.That(result.Changed, Is.EqualTo(1));
            Assert.That(OmniMaterialShaderSwitchService.IsApplied(material), Is.False);
        }
    }
}
