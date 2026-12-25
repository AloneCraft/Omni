using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 対数用の VFX の写しを実際に作って取り込み、描ける形になることと、壊れた写しを検査が見つけることを確かめます。
    /// 元の VFX は試験用のフォルダーへ複製して使い、終わりに写しごと消します。
    /// </summary>
    public sealed class OmniVfxCopyBuilderTests
    {
        private const string Folder = "Assets/__OmniVfxCopyTests";
        private const string CopyFolder = "Assets/Radial/Project/__OmniVfxCopyTests";
        private const string GraphCopyFolder = OmniGeneratedAssetPaths.VfxGraphRoot + "/Project/__OmniVfxCopyTests";
        private const string Samples = "Assets/Developer/Verification/Core/Generated/VFX/";

        [SetUp]
        public void SetUp()
        {
            CleanUp();
            AssetDatabase.CreateFolder("Assets", "__OmniVfxCopyTests");
        }

        [TearDown]
        public void CleanUp()
        {
            foreach (string folder in new[] { Folder, CopyFolder, GraphCopyFolder })
            {
                if (!Directory.Exists(folder)) continue;
                FileUtil.DeleteFileOrDirectory(folder);
                FileUtil.DeleteFileOrDirectory(folder + ".meta");
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private static string CopySample(string sample, string name = "Sample")
        {
            string path = Folder + "/" + name + Path.GetExtension(sample);
            Assert.That(AssetDatabase.CopyAsset(sample, path), Is.True, sample);
            return path;
        }

        private static string Build(string source)
        {
            Assert.That(OmniVfxCopyBuilder.TryBuild(new[] { source }, out Dictionary<string, string> failures), Is.True,
                string.Join("\n", failures.Values));
            Assert.That(OmniVfxCopyBuilder.Evaluate(source, out string reason), Is.EqualTo(OmniVfxCopyState.Current), reason);
            return OmniVfxCopyLedger.GetCopyPath(source);
        }

        private static OmniVfxCopyBuilder.Unit Plan(string source)
        {
            Assert.That(OmniVfxCopyBuilder.TryPlan(source, false, out List<OmniVfxCopyBuilder.Unit> units, out string error), Is.True, error);
            return units[units.Count - 1];
        }

        private static void Overwrite(string path, Func<string, string> edit)
        {
            string before = File.ReadAllText(path).Replace("\r\n", "\n"), after = edit(before);
            Assert.That(after, Is.Not.EqualTo(before), "試験の書き換えが効いていません");
            File.WriteAllText(path, after, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }

        private static IEnumerable<string> AllSamples() => AssetDatabase.FindAssets("t:VisualEffectAsset", new[] { "Assets" })
            .Select(AssetDatabase.GUIDToAssetPath).Where(path => !OmniVfxCopyLedger.IsCopyPath(path)).OrderBy(path => path, StringComparer.Ordinal);

        private static IEnumerable<string> EnumerateCopies() => AssetDatabase.FindAssets(string.Empty, new[] { "Assets/Radial" })
            .Select(AssetDatabase.GUIDToAssetPath).Where(path => File.Exists(path) && OmniVfxCopyLedger.IsCopyPath(path)).Distinct();

        [Test]
        public void プロジェクトの全部のVFXで写しの中身を作れる()
        {
            var failures = new List<string>();
            int count = 0;
            foreach (string path in AllSamples())
            {
                ++count;
                if (!OmniVfxCopyBuilder.TryPlan(path, false, out List<OmniVfxCopyBuilder.Unit> units, out string error))
                {
                    failures.Add(path + ": " + error);
                    continue;
                }

                OmniVfxCopyBuilder.Unit unit = units[units.Count - 1];
                if (unit.SourcePath != path) failures.Add(path + ": 最後が自分の写しではありません");
                if (unit.Blocks != Regex.Matches(unit.Text, "\n  m_BlockName: Omni Radial\n").Count) failures.Add(path + ": ブロックの数が合いません");
                OmniVfxCopyBuilder.TryPlan(path, false, out List<OmniVfxCopyBuilder.Unit> again, out _);
                if (!units.Select(item => item.Text).SequenceEqual(again.Select(item => item.Text))) failures.Add(path + ": 2 回目の中身が違います");
            }

            Assert.That(count, Is.GreaterThanOrEqualTo(33));
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [Test, Timeout(900000)]
        public void プロジェクトの全部のVFXで写しを取り込める()
        {
            string[] sources = AllSamples().ToArray();
            var before = new HashSet<string>(EnumerateCopies());
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                OmniVfxCopyBuilder.TryBuild(sources, out Dictionary<string, string> failures);
                TestContext.WriteLine("build " + sources.Length + " in " + watch.Elapsed);
                watch.Restart();
                var states = sources.Select(path => path + "=" + OmniVfxCopyBuilder.Evaluate(path, out _)).ToArray();
                TestContext.WriteLine("evaluate in " + watch.Elapsed + "\n" + string.Join("\n", states));
                Assert.That(failures, Is.Empty, string.Join("\n", failures.Values));
                Assert.That(states, Has.All.EndsWith("=" + OmniVfxCopyState.Current));
                watch.Restart();
                string[] errors = sources.Select(path => OmniVfxCopyInspector.TryInspect(Plan(path), out string error, true) ? null : error)
                    .Where(error => error != null).ToArray();
                TestContext.WriteLine("every pass in " + watch.Elapsed);
                Assert.That(errors, Is.Empty, string.Join("\n", errors));
            }
            finally
            {
                foreach (string copy in EnumerateCopies().ToArray())
                    if (!before.Contains(copy)) AssetDatabase.DeleteAsset(copy);
            }
        }

        [Test]
        public void 写しは元を変えず決めたGUIDで取り込まれる()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx");
            byte[] original = File.ReadAllBytes(source);

            string copy = Build(source);

            Assert.That(File.ReadAllBytes(source), Is.EqualTo(original));
            Assert.That(AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(copy), Is.Not.Null);
            Assert.That(AssetDatabase.AssetPathToGUID(copy), Is.EqualTo(OmniVfxCopyLedger.GetCopyGuid(AssetDatabase.AssetPathToGUID(source))));
            List<OmniVfxCopyInspector.PassRecord> passes = OmniVfxCopyInspector.ReadPasses(AssetDatabase.LoadAllAssetsAtPath(copy));
            Assert.That(passes, Is.Not.Empty);
            Assert.That(passes.All(pass => pass.HasBlock), Is.True);
        }

        [Test]
        public void 写しには取り込みへの割り込みを二重に入れない()
        {
            string copy = Build(CopySample(Samples + "VFX_Quad.vfx"));
            foreach (Shader shader in AssetDatabase.LoadAllAssetsAtPath(copy).OfType<Shader>())
                Assert.That(shader.FindPropertyIndex("_RadialGlobal_UseRadialTransform"), Is.LessThan(0), shader.name);
        }

        [Test]
        public void 元が変わると古いと分かり作り直せる()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx");
            string copy = Build(source), guid = AssetDatabase.AssetPathToGUID(copy);
            Overwrite(source, text => new Regex("m_UIPosition: \\{x: [^,]+,").Replace(text, "m_UIPosition: {x: 12345,", 1));
            Assert.That(OmniVfxCopyBuilder.Evaluate(source, out _), Is.EqualTo(OmniVfxCopyState.Stale));

            Assert.That(OmniVfxCopyRefresher.RefreshExistingCopies().ContainsKey(source), Is.False);

            Assert.That(OmniVfxCopyBuilder.Evaluate(source, out _), Is.EqualTo(OmniVfxCopyState.Current));
            StringAssert.Contains("12345", File.ReadAllText(copy));
            Assert.That(AssetDatabase.AssetPathToGUID(copy), Is.EqualTo(guid));
        }

        [Test]
        public void 元を移動すると写しも同じGUIDで動く()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx");
            string copy = Build(source), guid = AssetDatabase.AssetPathToGUID(copy);
            string moved = Folder + "/Moved.vfx";
            Assert.That(AssetDatabase.MoveAsset(source, moved), Is.Empty);

            Assert.That(OmniVfxCopyRefresher.RefreshExistingCopies().ContainsKey(moved), Is.False);

            Assert.That(File.Exists(copy), Is.False);
            Assert.That(AssetDatabase.GUIDToAssetPath(guid), Is.EqualTo(OmniVfxCopyLedger.GetCopyPath(moved)));
            Assert.That(OmniVfxCopyBuilder.Evaluate(moved, out _), Is.EqualTo(OmniVfxCopyState.Current));
        }

        [Test]
        public void 元が消えた写しは頼まれたときだけごみ箱へ移す()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx"), copy = Build(source);
            Assert.That(OmniVfxCopyRefresher.FindOrphanedCopies(), Has.No.Member(copy), "元があるうちは残す");
            Assert.That(AssetDatabase.DeleteAsset(source), Is.True);

            // 自動の作り直しは、元が消えた写しに触りません。
            OmniVfxCopyRefresher.RefreshExistingCopies();
            Assert.That(File.Exists(copy), Is.True);
            Assert.That(OmniVfxCopyRefresher.TrashOrphanedCopies(), Has.Member(copy));

            Assert.That(File.Exists(copy), Is.False);
            Assert.That(File.Exists(copy + ".meta"), Is.False);
        }

        [Test]
        public void 元が消えても直接直された写しは残す()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx"), copy = Build(source);
            Overwrite(copy, text => text + "# mine\n");
            Assert.That(AssetDatabase.DeleteAsset(source), Is.True);

            Assert.That(OmniVfxCopyRefresher.FindOrphanedCopies(), Has.No.Member(copy));

            Assert.That(File.Exists(copy), Is.True);
        }

        [Test]
        public void 元が消えてもSceneが使っている写しは残す()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx"), copy = Build(source);
            Assert.That(AssetDatabase.DeleteAsset(source), Is.True);
            var owner = new GameObject("Orphan user");
            try
            {
                owner.AddComponent<VisualEffect>().visualEffectAsset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(copy);
                Assert.That(OmniVfxCopyRefresher.FindOrphanedCopies(), Has.No.Member(copy));
                Assert.That(File.Exists(copy), Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void 写しに付けたAssetBundleの割り当てとラベルは作り直しても残る()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx"), copy = Build(source);
            AssetImporter importer = AssetImporter.GetAtPath(copy);
            importer.SetAssetBundleNameAndVariant("omnivfxcopytests", "hd");
            importer.SaveAndReimport();
            AssetDatabase.SetLabels(AssetDatabase.LoadMainAssetAtPath(copy), new[] { "OmniCopyLabel" });
            AssetDatabase.SaveAssets();
            Overwrite(source, text => new Regex("m_UIPosition: \\{x: [^,]+,").Replace(text, "m_UIPosition: {x: 12345,", 1));

            Build(source);

            StringAssert.Contains("12345", File.ReadAllText(copy));
            importer = AssetImporter.GetAtPath(copy);
            Assert.That(importer.assetBundleName + "." + importer.assetBundleVariant, Is.EqualTo("omnivfxcopytests.hd"));
            Assert.That(AssetDatabase.GetLabels(AssetDatabase.LoadMainAssetAtPath(copy)), Is.EqualTo(new[] { "OmniCopyLabel" }));
            importer.assetBundleName = string.Empty;
            AssetDatabase.RemoveUnusedAssetBundleNames();
        }

        [Test]
        public void ResourcesのVFXの写しはResourcesに入れない()
        {
            AssetDatabase.CreateFolder(Folder, "Resources");
            string source = Folder + "/Resources/OmniVfxCopyTestSpark.vfx";
            Assert.That(AssetDatabase.CopyAsset(Samples + "VFX_Quad.vfx", source), Is.True);

            string copy = Build(source);

            StringAssert.DoesNotContain("/Resources/", copy);
            Assert.That(Resources.LoadAll<VisualEffectAsset>("OmniVfxCopyTestSpark").Select(AssetDatabase.GetAssetPath), Is.EqualTo(new[] { source }));
        }

        [Test]
        public void 静的なMeshが使うシェーダーは対数版が無ければ作る()
        {
            // 利用者が書いた .shader の代わりです。この試験だけの名前なので、対数版はまだありません。
            string shaderPath = Folder + "/MeshOnly.shader";
            string unlit = File.ReadAllText(Path.GetFullPath("Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader"));
            File.WriteAllText(shaderPath, unlit.Replace("Shader \"Universal Render Pipeline/Unlit\"", "Shader \"Omni Tests/Mesh Only\""));
            AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
            string source = CopySample(Samples + "Modules/13_StaticMesh.vfx");
            string unlitGuid = AssetDatabase.AssetPathToGUID("Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader");
            Overwrite(source, text => text.Replace(unlitGuid, AssetDatabase.AssetPathToGUID(shaderPath)));
            string radialPath = RadialMaterialConverter.GetOmniOutputPath(shaderPath);
            try
            {
                Assert.That(File.Exists(radialPath), Is.False);
                // 調べるだけのときは作らず、作れないとも言いません。
                Assert.That(OmniVfxCopyBuilder.Evaluate(source, out string reason), Is.EqualTo(OmniVfxCopyState.Missing), reason);

                Build(source);

                Assert.That(Plan(source).MeshShaders, Is.EqualTo(new[] { radialPath }));

                // 元の .shader を直すと写しは古くなり、作り直すと対数版も新しくなります。
                File.WriteAllText(shaderPath, new Regex("Properties\\s*\\{").Replace(
                    File.ReadAllText(shaderPath), "$0\n        _OmniTestValue(\"Test\", Float) = 0", 1));
                AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
                Assert.That(OmniVfxCopyBuilder.Evaluate(source, out _), Is.EqualTo(OmniVfxCopyState.Stale));
                StringAssert.DoesNotContain("_OmniTestValue", File.ReadAllText(radialPath), "調べるだけのときは作り直しません");

                Build(source);

                StringAssert.Contains("_OmniTestValue", File.ReadAllText(radialPath));
                Assert.That(OmniVfxCopyBuilder.Evaluate(source, out reason), Is.EqualTo(OmniVfxCopyState.Current), reason);
            }
            finally
            {
                AssetDatabase.DeleteAsset(Path.GetDirectoryName(radialPath).Replace('\\', '/'));
            }
        }

        [Test]
        public void 代わりのシェーダーを登録した静的なMeshの写しは作った直後に最新と判定する()
        {
            // 開発環境の登録表にある組です（OmniRadialShaderSubstitutesTests）。
            const string original = "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/SharedAssets/Shaders/3DText.shader";
            const string substitute = "Assets/Developer/Verification/UrpPackageSamples/Samples3DTextRadialSource.shader";
            string source = CopySample(Samples + "Modules/13_StaticMesh.vfx");
            string unlitGuid = AssetDatabase.AssetPathToGUID("Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader");
            Overwrite(source, text => text.Replace(unlitGuid, AssetDatabase.AssetPathToGUID(original)));
            string radialPath = RadialMaterialConverter.GetOmniOutputPath(substitute);
            bool existed = File.Exists(radialPath);
            try
            {
                Build(source);

                Assert.That(Plan(source).MeshShaders, Is.EqualTo(new[] { radialPath }));
                Assert.That(OmniVfxCopyBuilder.Evaluate(source, out string reason), Is.EqualTo(OmniVfxCopyState.Current), reason);
            }
            finally
            {
                if (!existed) AssetDatabase.DeleteAsset(radialPath);
            }
        }

        [Test]
        public void RadialCameraの無いSceneとResourcesのVFXもビルドの準備と検証の対象にする()
        {
            string used = CopySample(Samples + "VFX_Quad.vfx", "Used"), scenePath = Folder + "/Level1.unity";
            AssetDatabase.CreateFolder(Folder, "Resources");
            string resource = Folder + "/Resources/OmniVfxCopyTestOnly.vfx";
            Assert.That(AssetDatabase.CopyAsset(Samples + "VFX_Mesh.vfx", resource), Is.True);
            UnityEngine.SceneManagement.Scene scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            try
            {
                new GameObject("Effect").AddComponent<VisualEffect>().visualEffectAsset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(used);
                Assert.That(UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, scenePath), Is.True);

                Assert.That(Omni.Editor.Build.OmniRadialBuildPreparation.CollectRadialBuildVfxAssets(new[] { scenePath }),
                    Is.SupersetOf(new[] { used, resource }));
                StringAssert.Contains(used, Assert.Throws<UnityEditor.Build.BuildFailedException>(
                    () => RadialVfxBuildValidator.ValidateScene(scene, Array.Empty<string>())).Message);

                Build(used);

                RadialVfxBuildValidator.ValidateScene(scene, Array.Empty<string>());
                StringAssert.Contains(resource, Assert.Throws<UnityEditor.Build.BuildFailedException>(
                    () => RadialVfxBuildValidator.ValidateScene(scene, new[] { resource })).Message);
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                    UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            }
        }

        [Test]
        public void 準備の状態は写しで決まる()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx");
            RadialVfxSceneState state = RadialVfxBackend.ScanAssetPaths(new[] { source });
            Assert.That(state.Backend, Is.EqualTo(RadialVfxBackendState.NeedsGeneration));
            Assert.That(RadialVfxBackend.ValidateForBuild(new[] { source }, out string missing), Is.False);
            StringAssert.Contains(source, missing);

            Assert.That(RadialVfxBackend.GenerateForAssetPaths(new[] { source }, out string error), Is.True, error);

            string copy = OmniVfxCopyLedger.GetCopyPath(source);
            // 表示中の Scene は写しを参照するので、写しのパスで聞いても元の VFX として答えます。
            state = RadialVfxBackend.ScanAssetPaths(new[] { copy, source });
            Assert.That(state.IsReady, Is.True, state.LastError);
            Assert.That(state.RequiredAssets, Is.EqualTo(1));
            Assert.That(RadialVfxBackend.ValidateForBuild(new[] { copy }, out error), Is.True, error);

            Overwrite(copy, text => text + "# mine\n");
            state = RadialVfxBackend.ScanAssetPaths(new[] { source });
            Assert.That(state.Backend, Is.EqualTo(RadialVfxBackendState.Faulted));
            StringAssert.Contains(copy, state.LastError);
            Assert.That(RadialVfxBackend.GenerateForAssetPaths(new[] { source }, out error), Is.False);
            StringAssert.Contains(source, error);
        }

        [Test]
        public void 直接直された写しは上書きせずに知らせる()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx"), copy = Build(source);
            Overwrite(copy, text => text + "# mine\n");
            string edited = File.ReadAllText(copy);

            Assert.That(OmniVfxCopyBuilder.Evaluate(source, out _), Is.EqualTo(OmniVfxCopyState.Edited));
            Assert.That(OmniVfxCopyBuilder.TryBuild(new[] { source }, out Dictionary<string, string> failures), Is.False);
            StringAssert.Contains(copy, failures[source]);
            Assert.That(OmniVfxCopyRefresher.RefreshExistingCopies(), Contains.Key(source));
            Assert.That(File.ReadAllText(copy), Is.EqualTo(edited));
        }

        [Test]
        public void 写しの場所にある別のファイルは上書きしない()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx"), copy = OmniVfxCopyLedger.GetCopyPath(source);
            Directory.CreateDirectory(Path.GetDirectoryName(copy));
            File.Copy(Samples + "VFX_Mesh.vfx", copy);
            byte[] original = File.ReadAllBytes(copy);

            Assert.That(OmniVfxCopyBuilder.Evaluate(source, out _), Is.EqualTo(OmniVfxCopyState.Foreign));
            Assert.That(OmniVfxCopyBuilder.TryBuild(new[] { source }, out _), Is.False);
            Assert.That(File.ReadAllBytes(copy), Is.EqualTo(original));
        }

        [Test]
        public void 知らない出力があれば理由を付けて作らない()
        {
            string source = CopySample(Samples + "VFX_Quad.vfx");
            // 今の作成メニューに無い、古い種類のデカールの出力です。
            string unknown = AssetDatabase.FindAssets("VFXDecalOutput t:MonoScript", new[] { "Packages/com.unity.visualeffectgraph" })
                .Single(guid => AssetDatabase.GUIDToAssetPath(guid).EndsWith("/VFXDecalOutput.cs", StringComparison.Ordinal));
            ReplaceOutputScript(source, unknown);

            Assert.That(OmniVfxCopyBuilder.TryBuild(new[] { source }, out Dictionary<string, string> failures), Is.False);
            StringAssert.Contains(source, failures[source]);
            Assert.That(File.Exists(OmniVfxCopyLedger.GetCopyPath(source)), Is.False);
        }

        [Test]
        public void プロジェクトに無い種類の出力は元と同じく外す()
        {
            // URP の環境で、HDRP の出力も持つ VFX を開いたときの形です。VFX Graph も読み込まずに外します。
            string source = CopySample(Samples + "VFX_Quad.vfx");
            ReplaceOutputScript(source, "ffffffffffffffffffffffffffffffff");
            Assert.That(OmniVfxCopyBuilder.TryPlan(source, false, out List<OmniVfxCopyBuilder.Unit> units, out string error), Is.True, error);
            Assert.That(units.Single().Blocks, Is.Zero);
        }

        /// <summary>最初の描画の出力を別の種類に替えます。取り込むと VFX Graph が読めない出力を消すので、ファイルだけを書き換えます。</summary>
        private static void ReplaceOutputScript(string path, string scriptGuid)
        {
            string text = File.ReadAllText(path).Replace("\r\n", "\n");
            string output = Regex.Split(text, "(?m)(?=^--- !u!)").First(document => document.Contains("\n  m_InputFlowSlot:") &&
                Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(ScriptGuid(document))).EndsWith("Output", StringComparison.Ordinal));
            File.WriteAllText(path, text.Replace(output, output.Replace(ScriptGuid(output), scriptGuid)));
        }

        [Test]
        public void 丸ごと入れたVFXも写して参照を替える()
        {
            string child = CopySample(Samples + "VFX_Quad.vfx", "Child"), childGuid = AssetDatabase.AssetPathToGUID(child);
            string parent = Folder + "/Parent.vfx";
            string contextGuid = AssetDatabase.FindAssets("VFXSubgraphContext t:MonoScript", new[] { "Packages/com.unity.visualeffectgraph" })
                .Single(guid => AssetDatabase.GUIDToAssetPath(guid).EndsWith("/VFXSubgraphContext.cs", StringComparison.Ordinal));
            string[] documents = Regex.Split(File.ReadAllText(child).Replace("\r\n", "\n"), "(?m)(?=^--- !u!)");
            string graph = documents.Single(document => Path.GetFileName(AssetDatabase.GUIDToAssetPath(ScriptGuid(document))) == "VFXGraph.cs");
            string graphId = Regex.Match(graph, "&(-?\\d+)").Groups[1].Value;
            string ui = documents.Single(document => Path.GetFileName(AssetDatabase.GUIDToAssetPath(ScriptGuid(document))) == "VFXUI.cs");
            Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(child), out _, out long assetId), Is.True);
            File.WriteAllText(parent, documents[0] + documents[1] +
                Regex.Replace(graph, "  m_Children:\n(?:  - [^\n]*\n)+", "  m_Children:\n  - {fileID: 777}\n") + ui +
                "--- !u!114 &777\nMonoBehaviour:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n" +
                "  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n  m_GameObject: {fileID: 0}\n  m_Enabled: 1\n" +
                "  m_EditorHideFlags: 0\n  m_Script: {fileID: 11500000, guid: " + contextGuid + ", type: 3}\n  m_Name: \n" +
                "  m_EditorClassIdentifier: \n  m_UIIgnoredErrors: []\n  m_Parent: {fileID: " + graphId + "}\n  m_Children: []\n" +
                "  m_UIPosition: {x: 0, y: 0}\n  m_UICollapsed: 0\n  m_UISuperCollapsed: 0\n  m_InputSlots: []\n  m_OutputSlots: []\n" +
                "  m_Label: \n  m_Data: {fileID: 0}\n  m_InputFlowSlot:\n  - link: []\n  m_OutputFlowSlot: []\n" +
                "  m_Subgraph: {fileID: " + assetId + ", guid: " + childGuid + ", type: 3}\n  m_InputFlowNames: []\n");
            AssetDatabase.ImportAsset(parent, ImportAssetOptions.ForceSynchronousImport);
            Assert.That(OmniVfxCopyInspector.ReadPasses(AssetDatabase.LoadAllAssetsAtPath(parent)), Is.Not.Empty, "試験の材料が描けません");

            string copy = Build(parent);

            Assert.That(File.ReadAllText(copy), Does.Contain(OmniVfxCopyLedger.GetCopyGuid(childGuid)).And.Not.Contain(childGuid));
            Assert.That(OmniVfxCopyBuilder.Evaluate(child, out _), Is.EqualTo(OmniVfxCopyState.Current));
            List<OmniVfxCopyInspector.PassRecord> passes = OmniVfxCopyInspector.ReadPasses(AssetDatabase.LoadAllAssetsAtPath(copy));
            Assert.That(passes, Is.Not.Empty);
            Assert.That(passes.All(pass => pass.HasBlock), Is.True);
        }

        [Test]
        public void ShaderGraphの副グラフの参照は写しへ替える()
        {
            const string sub = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", other = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", copy = "cccccccccccccccccccccccccccccccc";
            string Node(string id, string guid) => "{\n    \"m_Type\": \"UnityEditor.ShaderGraph.SubGraphNode\",\n    \"m_ObjectId\": \"" + id +
                "\",\n    \"m_SerializedSubGraph\": \"{\\n    \\\"subGraph\\\": {\\n        \\\"fileID\\\": 1,\\n        \\\"guid\\\": \\\"" + guid + "\\\"\\n    }\\n}\"\n}\n\n";
            string text = "{\n    \"m_Type\": \"UnityEditor.ShaderGraph.GraphData\",\n    \"m_ObjectId\": \"1\",\n    \"m_Nodes\": [],\n" +
                "    \"m_Edges\": [],\n    \"m_Path\": \"Mine\"\n}\n\n" + Node("2", sub) + Node("3", other);

            Assert.That(OmniShaderGraphInjector.EnumerateSerializedGuids(text), Is.EquivalentTo(new[] { sub, other }));
            string copied = OmniShaderGraphInjector.CreateVfxSceneDepthCopy(
                text, "Assets/A.shadergraph", new Dictionary<string, string> { { sub, copy } }, "0123456789abcdef0123456789abcdef", out int inserted);

            Assert.That(inserted, Is.Zero);
            Assert.That(copied, Does.Contain(copy).And.Contain(other).And.Not.Contain(sub));
        }

        [Test]
        public void ShaderGraphの写しだけが消えてもVFXの写しは元に戻る()
        {
            const string sand = "Assets/Developer/Verification/Integration/Generated/TerrainSand/TerrainSandComparison";
            string graph = CopySample(sand + "Smoke.shadergraph", "Smoke"), source = CopySample(sand + ".vfx");
            Overwrite(source, text => text.Replace(AssetDatabase.AssetPathToGUID(sand + "Smoke.shadergraph"), AssetDatabase.AssetPathToGUID(graph)));
            string copy = Build(source), graphCopy = OmniVfxCopyLedger.GetCopyPath(graph);
            Assert.That(File.Exists(graphCopy), Is.True);

            // Unity は、Graph が無いまま VFX の写しを取り込み直します。パスが元と違う、壊れた結果になります。
            Assert.That(AssetDatabase.DeleteAsset(graphCopy), Is.True);
            AssetDatabase.ImportAsset(copy, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            Assert.That(OmniVfxCopyBuilder.Evaluate(source, out _), Is.EqualTo(OmniVfxCopyState.Stale));

            Assert.That(OmniVfxCopyRefresher.RefreshExistingCopies().ContainsKey(source), Is.False);

            Assert.That(File.Exists(graphCopy), Is.True);
            Assert.That(OmniVfxCopyInspector.TryInspect(Plan(source), out string error), Is.True, error);

            // ファイルは全部そろっていて、取り込みの結果だけが壊れているときも直します。
            byte[] graphBytes = File.ReadAllBytes(graphCopy), metaBytes = File.ReadAllBytes(graphCopy + ".meta");
            Assert.That(AssetDatabase.DeleteAsset(graphCopy), Is.True);
            AssetDatabase.ImportAsset(copy, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            File.WriteAllBytes(graphCopy, graphBytes);
            File.WriteAllBytes(graphCopy + ".meta", metaBytes);
            AssetDatabase.ImportAsset(graphCopy, ImportAssetOptions.ForceSynchronousImport);
            Assert.That(OmniVfxCopyInspector.TryInspect(Plan(source), out _), Is.False, "試験の材料が壊れていません");
            Assert.That(OmniVfxCopyBuilder.Evaluate(source, out _), Is.EqualTo(OmniVfxCopyState.Unverified));

            Assert.That(OmniVfxCopyRefresher.RefreshExistingCopies().ContainsKey(source), Is.False);

            Assert.That(OmniVfxCopyInspector.TryInspect(Plan(source), out error), Is.True, error);
        }

        private static string ScriptGuid(string document) => Regex.Match(document, "m_Script: \\{fileID: 11500000, guid: (\\w+)").Groups[1].Value;

        [Test]
        public void ブロックが抜けた写しを検査が見つける() => AssertInspectionFails(
            text => new Regex("  m_Disabled: 0\n(  m_ActivationSlot: [^\n]+\n  m_BlockName: Omni Radial)").Replace(text, "  m_Disabled: 1\n$1", 1)
                .Replace("m_SerializableObject: True\n    m_Space: -1\n  m_Property:\n    name: _vfx_enabled", "m_SerializableObject: False\n    m_Space: -1\n  m_Property:\n    name: _vfx_enabled"));

        [Test]
        public void 足すHLSLが見つからない写しを検査が見つける() => AssertInspectionFails(
            text => Regex.Replace(text, "  m_ShaderFile: \\{[^}]*\\}", "  m_ShaderFile: {fileID: 0}"));

        [Test]
        public void コンパイルできない写しを検査が見つける() => AssertInspectionFails(
            // パスの数も、対数の処理の名前（OmniVfxCopyBlock）も元のままで、中身だけがコンパイルできない形です。
            text => Regex.Replace(text, "  m_HLSLCode: \n  m_ShaderFile: \\{[^}]*\\}",
                    "  m_HLSLCode: \"void Broken(inout VFXAttributes attributes)\\n{\\n    OmniVfxCopyBlockMissing(attributes);\\n}\"\n  m_ShaderFile: {fileID: 0}")
                .Replace("selection: OmniRadialVfx\n", "selection: Broken\n"));

        [Test]
        public void 出力が消えた写しを検査が見つける() => AssertInspectionFails(
            text => string.Concat(Regex.Split(text, "(?m)(?=^--- !u!)").Select(document => document.Contains("\n  m_InputFlowSlot:") &&
                Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(ScriptGuid(document))).EndsWith("Output", StringComparison.Ordinal)
                    ? Regex.Replace(document, "m_Script: \\{[^}]*\\}", "m_Script: {fileID: 0}") : document)));

        private static void AssertInspectionFails(Func<string, string> breakCopy)
        {
            // 壊れた写しの取り込みは Console に誤りを出します。ここで見たいのは、検査が自分で見つけるかです。
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            string source = CopySample(Samples + "VFX_Quad.vfx"), copy = Build(source);
            OmniVfxCopyBuilder.Unit unit = Plan(source);
            Assert.That(OmniVfxCopyInspector.TryInspect(unit, out string error), Is.True, error);
            Overwrite(copy, breakCopy);
            Assert.That(OmniVfxCopyInspector.TryInspect(unit, out error), Is.False, "壊れた写しが検査に通りました");
            TestContext.WriteLine(error);
        }

        [Test]
        public void 静的なMeshの出力は対数版のシェーダーを使う()
        {
            string source = CopySample(Samples + "Modules/13_StaticMesh.vfx");
            string copy = Build(source);
            OmniVfxCopyBuilder.Unit unit = Plan(source);
            Assert.That(unit.MeshShaders, Is.Not.Empty);
            Assert.That(AssetDatabase.GetDependencies(copy, false), Is.SupersetOf(unit.MeshShaders));
        }

        [Test]
        public void 奥行きを読むShaderGraphは別の写しにして参照を替える()
        {
            string graph = AssetDatabase.FindAssets("t:Shader", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).Distinct()
                .Where(path => path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("Assets/Radial/", StringComparison.Ordinal))
                .First(path => OmniShaderGraphInjector.ReadsSceneEyeDepth(File.ReadAllText(path)));
            string text = File.ReadAllText(graph);

            string copied = OmniShaderGraphInjector.CreateVfxSceneDepthCopy(text, graph, null, "0123456789abcdef0123456789abcdef", out int inserted);

            Assert.That(inserted, Is.GreaterThan(0), graph);
            Assert.That(Regex.Matches(copied, "\"m_FunctionName\": ?\"OmniSceneEye\"").Count, Is.EqualTo(inserted));
            StringAssert.Contains("Hidden/Omni/VFX", copied);
            Assert.That(OmniShaderGraphInjector.CreateVfxSceneDepthCopy(text, graph, null, "0123456789abcdef0123456789abcdef", out _), Is.EqualTo(copied));
        }
    }
}
