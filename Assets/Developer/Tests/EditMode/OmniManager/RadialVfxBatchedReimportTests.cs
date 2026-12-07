using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// VFX の取り込み直し（<see cref="RadialVfxBackend.ForceReimport"/>）が、資産の数によらず1回の Asset Pipeline Refresh に
    /// まとまり、まとめても取り込みのフックが全ての資産へ Radial のパッチを当てることを確かめます。
    /// <para>
    /// 利用者の取り込み試験（URPDemo、6000.6.4f1）では、パッチの無い VFX 62 件を1件ずつ ImportAsset したため、
    /// Refresh が 62 回走っていました。Refresh の回数は、Refresh ごとに1回呼ばれる OnPostprocessAllAssets で数えます。
    /// </para>
    /// </summary>
    public sealed class RadialVfxBatchedReimportTests
    {
        [Test]
        public void ImportHookFault_AMissingMemberOrTypeIsAnUnsupportedVersion_OtherFailuresAreNot()
        {
            // この Unity／VFX Graph の版に、取り込みのフックに使う内部のメンバーや型が無いときは「未対応の版」（警告）。想定外の失敗はエラーのまま
            Assert.That(RadialVfxImportHook.IsUnsupportedVersionFault(new MissingMemberException("T", "m")), Is.True);
            Assert.That(RadialVfxImportHook.IsUnsupportedVersionFault(new TypeLoadException("x")), Is.True);
            Assert.That(RadialVfxImportHook.IsUnsupportedVersionFault(new InvalidOperationException("x")), Is.False);
            Assert.That(RadialVfxImportHook.IsUnsupportedVersionFault(new NullReferenceException()), Is.False);
        }

        private const string Folder = "Assets/__OmniVfxBatchedReimportTest";
        private static readonly string[] Paths =
        {
            Folder + "/A.vfx",
            Folder + "/B.vfx",
            Folder + "/C.vfx",
        };

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            Assert.That(VfxGraphAuthoring.CheckEnvironment(out string reason), Is.True, reason);
            Assert.That(RadialVfxImportHook.IsInstalled, Is.True, RadialVfxImportHook.Fault);
            foreach (string path in Paths) AuthorMinimal(path);
            AssertAllPatched();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            RadialVfxReimportBatchRecorder.Stop();
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
        }

        [TearDown]
        public void TearDown()
        {
            RadialVfxReimportBatchRecorder.Stop();
        }

        [Test]
        public void ForceReimport_複数のVFXを1回のRefreshで取り込み直し全てにパッチが当たる()
        {
            int patchCalls = RadialVfxImportHook.PatchCalls;
            RadialVfxReimportBatchRecorder.Start(Folder);
            RadialVfxBackend.ForceReimport(Paths);
            List<string[]> batches = RadialVfxReimportBatchRecorder.Stop();

            Assert.That(batches.Count, Is.EqualTo(1), Describe(batches));
            Assert.That(batches[0], Is.EquivalentTo(Paths));
            Assert.That(RadialVfxImportHook.PatchCalls - patchCalls, Is.GreaterThanOrEqualTo(Paths.Length),
                "取り込み直しで取り込みのフックが呼ばれていません。");
            AssertAllPatched();
        }

        /// <summary>
        /// 対照: 修正前の形（1件ずつ ImportAsset）では、資産の数だけ Refresh が走ることを、同じ数え方で確かめます
        /// （数え方が Refresh の回数を区別できることの確認を兼ねます）。
        /// </summary>
        [Test]
        public void 対照_1件ずつImportAssetするとVFXの数だけRefreshが走る()
        {
            RadialVfxReimportBatchRecorder.Start(Folder);
            foreach (string path in Paths)
            {
                AssetDatabase.ImportAsset(path,
                    ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }
            List<string[]> batches = RadialVfxReimportBatchRecorder.Stop();

            Assert.That(batches.Count, Is.EqualTo(Paths.Length), Describe(batches));
            AssertAllPatched();
        }

        [Test]
        public void ForceReimport_空の一覧では何も取り込まない()
        {
            RadialVfxReimportBatchRecorder.Start(Folder);
            RadialVfxBackend.ForceReimport(Array.Empty<string>());
            RadialVfxBackend.ForceReimport(null);
            Assert.That(RadialVfxReimportBatchRecorder.Stop(), Is.Empty);
        }

        private static void AuthorMinimal(string path)
        {
            VfxGraphAuthoring.Author(path, graph =>
            {
                object spawner = graph.Context("VFXBasicSpawner", new Vector2(0f, 0f));
                graph.SetValue(graph.Slot(graph.Block(spawner, "VFXSpawnerConstantRate"), "Rate"), 10f);
                object initialize = graph.Context("VFXBasicInitialize", new Vector2(0f, 300f));
                graph.Set(graph.DataOf(initialize), "capacity", 16u);
                graph.SetSpace(initialize, "Local");
                graph.Link(spawner, initialize);
                graph.Set(graph.DataOf(initialize), "boundsMode", "Manual");
                graph.SetValue(graph.Slot(initialize, "bounds"), graph.Box(Vector3.zero, new Vector3(4f, 4f, 4f)));
                object output = graph.Context("VFXPlanarPrimitiveOutput", new Vector2(0f, 700f));
                graph.Set(output, "primitiveType", "Quad");
                graph.Link(initialize, output);
            });
        }

        private static void AssertAllPatched()
        {
            foreach (string path in Paths)
            {
                var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.VFX.VisualEffectAsset>(path);
                Assert.That(asset, Is.Not.Null, path);
                RadialVfxBackend.CountPatchedShaders(asset, out int renderShaders, out int patchedShaders);
                Assert.That(renderShaders, Is.GreaterThan(0), "表示用シェーダーがありません: " + path);
                Assert.That(patchedShaders, Is.EqualTo(renderShaders), "Radial のパッチが当たっていません: " + path);
            }
        }

        private static string Describe(List<string[]> batches)
        {
            var parts = new List<string>(batches.Count);
            foreach (string[] batch in batches) parts.Add("[" + string.Join(", ", batch) + "]");
            return "Refresh ごとの取り込み: " + string.Join(" ", parts);
        }
    }

    /// <summary>
    /// 記録中だけ、Refresh ごとの OnPostprocessAllAssets で、指定したフォルダの下で取り込まれた資産を1組として残します
    /// （記録していないときは何もしません）。
    /// </summary>
    internal sealed class RadialVfxReimportBatchRecorder : AssetPostprocessor
    {
        private static string s_Prefix;
        private static List<string[]> s_Batches;

        internal static void Start(string folder)
        {
            s_Prefix = folder.TrimEnd('/') + "/";
            s_Batches = new List<string[]>();
        }

        internal static List<string[]> Stop()
        {
            List<string[]> batches = s_Batches ?? new List<string[]>();
            s_Prefix = null;
            s_Batches = null;
            return batches;
        }

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (s_Batches == null || importedAssets == null) return;
            var hits = new List<string>();
            foreach (string path in importedAssets)
            {
                if (path != null && path.StartsWith(s_Prefix, StringComparison.Ordinal)) hits.Add(path);
            }
            if (hits.Count > 0) s_Batches.Add(hits.ToArray());
        }
    }
}
