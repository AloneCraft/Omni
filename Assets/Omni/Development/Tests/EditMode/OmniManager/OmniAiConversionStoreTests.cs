using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Omni.Editor.Manager.AiConversion;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 個人の作業記録（<see cref="OmniAiConversionStore"/>）の読み書き、退避、戻しを確かめます。
    /// プロジェクトの場所は一時フォルダに差し替え、Unity のごみ箱は呼ばずに差し込んだ関数で代わりにします。
    /// </summary>
    public sealed class OmniAiConversionStoreTests
    {
        private const string Guid = "0123456789abcdef0123456789abcdef";
        private const string Shader = "Assets/Example/Foo.shader";
        private const string Include = "Assets/Example/Common.hlsl";
        private const string Created = "Assets/Example/New.hlsl";

        private string m_Root;
        private OmniAiConversionStore m_Store;

        [SetUp]
        public void SetUp()
        {
            m_Root = Path.Combine(Path.GetTempPath(), "OmniAiConversionStoreTests-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Root);
            m_Store = new OmniAiConversionStore(m_Root);
            WriteProject(Shader, "shader v1");
            WriteProject(Include, "include v1");
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Root != null && Directory.Exists(m_Root))
            {
                string cleanup = Path.DirectorySeparatorChar == '\\' ? @"\\?\" + Path.GetFullPath(m_Root) : m_Root;
                Directory.Delete(cleanup, true);
            }
        }

        private void WriteProject(string relative, string text)
        {
            string path = Path.Combine(m_Root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private string ReadProject(string relative) =>
            File.ReadAllText(Path.Combine(m_Root, relative.Replace('/', Path.DirectorySeparatorChar)));

        private bool Exists(string relative) =>
            File.Exists(Path.Combine(m_Root, relative.Replace('/', Path.DirectorySeparatorChar)));

        private void DeleteProject(string relative) =>
            File.Delete(Path.Combine(m_Root, relative.Replace('/', Path.DirectorySeparatorChar)));

        // ── 場所 ────────────────────────────────────────────────────

        [Test]
        public void Paths_AreUnderUserSettingsAndKeyedByGuid()
        {
            string expectedDirectory = Path.Combine(m_Root, "UserSettings", "Omni", "AiConversion", Guid);
            Assert.AreEqual(Path.GetFullPath(expectedDirectory), Path.GetFullPath(m_Store.DirectoryFor(Guid)));
            Assert.AreEqual(Path.Combine(m_Store.DirectoryFor(Guid), "request.json"), m_Store.RequestPath(Guid));
            Assert.AreEqual(Path.Combine(m_Store.DirectoryFor(Guid), "judge.json"), m_Store.JudgePath(Guid));
            Assert.AreEqual(Path.Combine(m_Store.DirectoryFor(Guid), "result.json"), m_Store.ResultPath(Guid));
            Assert.AreEqual("UserSettings/Omni/AiConversion/" + Guid + "/result.json", OmniAiConversionStore.ResultRelativePath(Guid));
        }

        [TestCase("")]
        [TestCase("abc")]
        [TestCase("../../../etc")]
        [TestCase("0123456789abcdef0123456789abcdeg")]
        [TestCase("0123456789abcdef0123456789abcdef0")]
        public void InvalidGuid_NeverTouchesTheFileSystem(string guid)
        {
            Assert.IsFalse(OmniAiConversionStore.IsValidGuid(guid));
            Assert.Throws<ArgumentException>(() => m_Store.DirectoryFor(guid));
            Assert.IsNull(m_Store.LoadRequest(guid));
            Assert.IsNull(m_Store.LoadJudge(guid));
            Assert.IsNull(m_Store.LoadResult(guid));
            Assert.IsFalse(m_Store.SaveRequest(guid, new OmniAiRequest()));
            Assert.IsNull(m_Store.CreateSnapshot(guid, 1, new[] { Shader }));
            Assert.IsNull(m_Store.DescribeRestore(guid, 1));
        }

        [Test]
        public void ToAbsolute_RejectsUnsafePaths()
        {
            Assert.IsNull(m_Store.ToAbsolute("../x"));
            Assert.IsNull(m_Store.ToAbsolute("/x"));
            Assert.IsNull(m_Store.ToAbsolute("C:/x"));
            Assert.IsNotNull(m_Store.ToAbsolute(Shader));
        }

        // ── 読み書き ────────────────────────────────────────────────

        [Test]
        public void MissingFiles_LoadAsNull()
        {
            Assert.IsNull(m_Store.LoadRequest(Guid));
            Assert.IsNull(m_Store.LoadJudge(Guid));
            Assert.IsNull(m_Store.LoadResult(Guid));
            Assert.IsNull(m_Store.LoadManifest(Guid, 1));
            Assert.IsNull(m_Store.ResultLastWriteUtc(Guid));
        }

        [Test]
        public void Request_RoundTrips()
        {
            var request = new OmniAiRequest
            {
                source = Shader,
                mode = OmniAiRequest.ModeAgent,
                attempt = 2,
                graphMode = OmniAiRequest.GraphManual,
                experimental = true,
                sourceFingerprintAtRequest = "abc",
                createdUtc = "2026-10-10T00:00:00.0000000Z",
            };
            request.watchedPaths.Add(Shader);
            request.watchedPaths.Add(Include);

            Assert.IsTrue(m_Store.SaveRequest(Guid, request));
            OmniAiRequest loaded = m_Store.LoadRequest(Guid);
            Assert.IsNotNull(loaded);
            Assert.AreEqual(Shader, loaded.source);
            Assert.AreEqual(2, loaded.attempt);
            Assert.AreEqual(OmniAiRequest.GraphManual, loaded.graphMode);
            Assert.IsTrue(loaded.experimental);
            CollectionAssert.AreEqual(new[] { Shader, Include }, loaded.watchedPaths);
        }

        [Test]
        public void Judge_RoundTrips()
        {
            var report = new OmniJudgeReport { source = Shader, kind = OmniJudgeReport.KindShaderLab, passed = false, firstFailure = "J3" };
            report.stages.Add(new OmniJudgeStage { id = "J3", ok = false, detail = "mul(UNITY_MATRIX_VP" });
            report.silent.Add(new OmniJudgeSilentHit { file = Shader, line = 12, pattern = "mul(UNITY_MATRIX_VP,", pass = "Forward" });

            Assert.IsTrue(m_Store.SaveJudge(Guid, report));
            OmniJudgeReport loaded = m_Store.LoadJudge(Guid);
            Assert.IsNotNull(loaded);
            Assert.AreEqual("J3", loaded.firstFailure);
            Assert.AreEqual(12, loaded.silent[0].line);
        }

        [Test]
        public void Result_RoundTripsAndKeepsTimestamp()
        {
            var result = new OmniAiConversionResult
            {
                schema = OmniAiConversionResult.SchemaId,
                source = Shader,
                attempt = 1,
                route = "C",
                action = "none",
            };
            Assert.IsTrue(m_Store.SaveResult(Guid, result));
            Assert.IsNotNull(m_Store.ResultLastWriteUtc(Guid));
            OmniAiConversionResult loaded = m_Store.LoadResult(Guid);
            Assert.IsNotNull(loaded);
            Assert.AreEqual("C", loaded.route);
        }

        [Test]
        public void CorruptOrForeignFiles_LoadAsNullWithoutThrowing()
        {
            Directory.CreateDirectory(m_Store.DirectoryFor(Guid));
            File.WriteAllText(m_Store.RequestPath(Guid), "{ not json");
            File.WriteAllText(m_Store.JudgePath(Guid), string.Empty);
            File.WriteAllBytes(m_Store.ResultPath(Guid), new byte[] { 0xFF, 0xFE, 0x00, 0x01 });
            Assert.IsNull(m_Store.LoadRequest(Guid));
            Assert.IsNull(m_Store.LoadJudge(Guid));
            Assert.IsNull(m_Store.LoadResult(Guid));

            // 形式が違う（schema が合わない）ものも、使わない。
            File.WriteAllText(m_Store.RequestPath(Guid), "{ \"schema\": \"omni.ai-request/9\", \"source\": \"x\" }");
            File.WriteAllText(m_Store.ResultPath(Guid), "{ \"schema\": \"other\" }");
            Assert.IsNull(m_Store.LoadRequest(Guid));
            Assert.IsNull(m_Store.LoadResult(Guid));
        }

        [Test]
        public void Save_LeavesNoTemporaryFiles()
        {
            m_Store.SaveRequest(Guid, new OmniAiRequest { source = Shader });
            m_Store.SaveRequest(Guid, new OmniAiRequest { source = Shader, attempt = 2 });
            string[] files = Directory.GetFiles(m_Store.DirectoryFor(Guid));
            Assert.AreEqual(1, files.Length, string.Join(",", files));
            Assert.AreEqual(2, m_Store.LoadRequest(Guid).attempt);
        }

        [Test]
        public void ArchiveResult_MovesTheResultAside()
        {
            Assert.IsFalse(m_Store.ArchiveResult(Guid, 1));
            m_Store.SaveResult(Guid, new OmniAiConversionResult { schema = OmniAiConversionResult.SchemaId, source = Shader, attempt = 1 });
            Assert.IsTrue(m_Store.ArchiveResult(Guid, 1));
            Assert.IsNull(m_Store.LoadResult(Guid));
            Assert.IsTrue(File.Exists(Path.Combine(m_Store.DirectoryFor(Guid), "result.1.json")));
        }

        // ── 退避 ────────────────────────────────────────────────────

        [Test]
        public void Snapshot_CopiesFilesAndRecordsHashes()
        {
            OmniAiSnapshotManifest manifest = m_Store.CreateSnapshot(Guid, 1, new[] { Shader, Include, Created });
            Assert.IsNotNull(manifest);
            Assert.AreEqual(3, manifest.files.Count);
            Assert.AreEqual(OmniAiSnapshotManifest.Absent, manifest.files.Single(f => f.path == Created).sha256);
            Assert.AreEqual(64, manifest.files.Single(f => f.path == Shader).sha256.Length);

            string copy = Path.Combine(m_Store.SnapshotDirectory(Guid, 1), "files", "Assets", "Example", "Foo.shader");
            Assert.AreEqual("shader v1", File.ReadAllText(copy));

            OmniAiSnapshotManifest loaded = m_Store.LoadManifest(Guid, 1);
            Assert.IsNotNull(loaded);
            Assert.AreEqual(3, loaded.files.Count);
        }

        [Test]
        public void Snapshot_LongBackupPath_RestoresOriginalBytes()
        {
            // 元のShaderは通常の長さでも、GUID別の退避階層とatomic一時名でMAX_PATHを超える。
            string relative = "Assets/LongBackup";
            string copy;
            do
            {
                relative += "/NestedFolder";
                copy = Path.Combine(m_Store.SnapshotDirectory(Guid, 1), "files", relative, "Source.shader");
            } while (copy.Length <= 280);
            relative += "/Source.shader";
            Assert.Less(m_Store.ToAbsolute(relative).Length, 240, "The source itself must remain below MAX_PATH.");
            WriteProject(relative, "original shader bytes");

            bool created = m_Store.TryCreateSnapshot(Guid, 1, new[] { relative }, out var manifest, out string error);
            Assert.IsTrue(created, error);
            Assert.IsNotNull(manifest);
            WriteProject(relative, "edited by AI");
            m_Store.RecordAiOutput(Guid, 1);
            OmniAiRestoreReport restored = m_Store.Restore(Guid, 1);
            Assert.IsEmpty(restored.Failed);
            CollectionAssert.Contains(restored.Restored, relative);
            Assert.AreEqual("original shader bytes", ReadProject(relative));
            Assert.IsTrue(m_Store.TryCreateSnapshot(Guid, 1, new[] { relative }, out _, out error), error);
        }

        [Test]
        public void Snapshot_RejectsUnsafePathsWithoutCreatingAnything()
        {
            bool ok = m_Store.TryCreateSnapshot(Guid, 1, new[] { Shader, "../escape.txt" }, out OmniAiSnapshotManifest manifest, out string error);
            Assert.IsFalse(ok);
            Assert.IsNull(manifest);
            Assert.IsNotEmpty(error);
            Assert.IsFalse(Directory.Exists(m_Store.SnapshotDirectory(Guid, 1)));
        }

        [Test]
        public void Snapshot_DeduplicatesAndRecreates()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader, Shader.ToLowerInvariant(), "./" + Shader });
            Assert.AreEqual(1, m_Store.LoadManifest(Guid, 1).files.Count);

            WriteProject(Shader, "shader v2");
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader });
            string copy = Path.Combine(m_Store.SnapshotDirectory(Guid, 1), "files", "Assets", "Example", "Foo.shader");
            Assert.AreEqual("shader v2", File.ReadAllText(copy));
        }

        // ── 戻しの説明 ──────────────────────────────────────────────

        [Test]
        public void Describe_UnchangedFilesNeedNothing()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader, Include });
            IReadOnlyList<OmniAiRestoreItem> items = m_Store.DescribeRestore(Guid, 1);
            Assert.AreEqual(2, items.Count);
            Assert.IsTrue(items.All(i => i.Change == OmniAiRestoreChange.Unchanged));
        }

        [Test]
        public void Describe_ClassifiesModifiedCreatedAndDeleted()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader, Include, Created });
            m_Store.RecordAiOutput(Guid, 1);
            WriteProject(Shader, "shader by AI");
            WriteProject(Created, "created by AI");
            DeleteProject(Include);
            m_Store.RecordAiOutput(Guid, 1, null, true);

            IReadOnlyList<OmniAiRestoreItem> items = m_Store.DescribeRestore(Guid, 1);
            Assert.AreEqual(OmniAiRestoreChange.Modified, items.Single(i => i.Path == Shader).Change);
            Assert.AreEqual(OmniAiRestoreChange.Created, items.Single(i => i.Path == Created).Change);
            Assert.AreEqual(OmniAiRestoreChange.Deleted, items.Single(i => i.Path == Include).Change);
            Assert.IsTrue(items.All(i => i.AfterAiKnown && !i.HumanEditedAfterAi));
        }

        [Test]
        public void Describe_DetectsHumanEditAfterAi()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader, Include });
            WriteProject(Shader, "shader by AI");
            m_Store.RecordAiOutput(Guid, 1);
            WriteProject(Shader, "shader by AI, then a human fixed it");

            IReadOnlyList<OmniAiRestoreItem> items = m_Store.DescribeRestore(Guid, 1);
            OmniAiRestoreItem shader = items.Single(i => i.Path == Shader);
            Assert.AreEqual(OmniAiRestoreChange.Modified, shader.Change);
            Assert.IsTrue(shader.AfterAiKnown);
            Assert.IsTrue(shader.HumanEditedAfterAi);
            Assert.IsFalse(items.Single(i => i.Path == Include).HumanEditedAfterAi);
        }

        [Test]
        public void Describe_WithoutAfterAiRecord_CannotDetectHumanEdits()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader });
            WriteProject(Shader, "changed");
            OmniAiRestoreItem item = m_Store.DescribeRestore(Guid, 1).Single();
            Assert.IsFalse(item.AfterAiKnown);
            Assert.IsFalse(item.HumanEditedAfterAi);
        }

        [Test]
        public void RecordAiOutput_DoesNotOverwriteUnlessAsked()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader });
            WriteProject(Shader, "first AI output");
            Assert.IsTrue(m_Store.RecordAiOutput(Guid, 1));
            WriteProject(Shader, "second");
            Assert.IsTrue(m_Store.RecordAiOutput(Guid, 1));
            Assert.IsTrue(m_Store.DescribeRestore(Guid, 1).Single().HumanEditedAfterAi);

            Assert.IsTrue(m_Store.RecordAiOutput(Guid, 1, null, true));
            Assert.IsFalse(m_Store.DescribeRestore(Guid, 1).Single().HumanEditedAfterAi);
        }

        [Test]
        public void Describe_ExtraPathsAreTreatedAsCreatedByAi()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader });
            WriteProject(Created, "created by AI");
            IReadOnlyList<OmniAiRestoreItem> items = m_Store.DescribeRestore(Guid, 1, new[] { Created, "../bad" });
            Assert.AreEqual(OmniAiRestoreChange.Created, items.Single(i => i.Path == Created).Change);
            Assert.AreEqual(2, items.Count);
        }

        [Test]
        public void Describe_WithoutSnapshot_ReturnsNull()
        {
            Assert.IsNull(m_Store.DescribeRestore(Guid, 7));
        }

        // ── 戻す ────────────────────────────────────────────────────

        [Test]
        public void Restore_WritesOriginalsBackAndTrashesCreatedFiles()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader, Include });
            WriteProject(Shader, "shader by AI");
            DeleteProject(Include);
            WriteProject(Created, "created by AI");

            var trashed = new List<string>();
            OmniAiRestoreReport report = m_Store.Restore(Guid, 1, null, new[] { Created }, path =>
            {
                trashed.Add(path);
                DeleteProject(path);
                return true;
            });

            Assert.IsTrue(report.Succeeded, string.Join(",", report.Failed));
            Assert.AreEqual("shader v1", ReadProject(Shader));
            Assert.AreEqual("include v1", ReadProject(Include));
            Assert.IsFalse(Exists(Created));
            CollectionAssert.AreEquivalent(new[] { Shader, Include }, report.Restored);
            CollectionAssert.AreEqual(new[] { Created }, trashed);
            CollectionAssert.AreEqual(new[] { Created }, report.Trashed);
            Assert.IsTrue(m_Store.DescribeRestore(Guid, 1, new[] { Created }).All(i => i.Change == OmniAiRestoreChange.Unchanged));
        }

        [Test]
        public void Restore_OnlyTheRequestedPaths()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader, Include });
            WriteProject(Shader, "shader by AI");
            WriteProject(Include, "include by AI");

            OmniAiRestoreReport report = m_Store.Restore(Guid, 1, new[] { Include });
            Assert.AreEqual("shader by AI", ReadProject(Shader));
            Assert.AreEqual("include v1", ReadProject(Include));
            CollectionAssert.AreEqual(new[] { Include }, report.Restored);
        }

        [Test]
        public void Restore_ReportsFailedTrash()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader });
            WriteProject(Created, "created by AI");
            OmniAiRestoreReport report = m_Store.Restore(Guid, 1, null, new[] { Created }, path => false);
            Assert.IsFalse(report.Succeeded);
            CollectionAssert.AreEqual(new[] { Created }, report.Failed);
            Assert.IsTrue(Exists(Created));
        }

        [Test]
        public void Restore_NeverTrashesPathsOutsideAiVisibleLocations()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader });
            const string generated = "Assets/Radial/Generated.shader";
            WriteProject(generated, "generated");
            bool called = false;
            OmniAiRestoreReport report = m_Store.Restore(Guid, 1, null, new[] { generated }, path =>
            {
                called = true;
                return true;
            });
            Assert.IsFalse(called);
            CollectionAssert.Contains(report.Failed, generated);
            Assert.IsTrue(Exists(generated));
        }

        [Test]
        public void Restore_WithoutSnapshot_Fails()
        {
            OmniAiRestoreReport report = m_Store.Restore(Guid, 3);
            Assert.IsFalse(report.Succeeded);
            Assert.AreEqual(0, report.Restored.Count);
        }

        [Test]
        public void Restore_RestoresHumanEditedFilesToo_ButDescribeWarnsFirst()
        {
            m_Store.CreateSnapshot(Guid, 1, new[] { Shader });
            WriteProject(Shader, "by AI");
            m_Store.RecordAiOutput(Guid, 1);
            WriteProject(Shader, "by human");
            Assert.IsTrue(m_Store.DescribeRestore(Guid, 1).Single().HumanEditedAfterAi);

            m_Store.Restore(Guid, 1);
            Assert.AreEqual("shader v1", ReadProject(Shader));
        }

        [Test]
        public void Sha256Hex_MatchesKnownValue()
        {
            Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                OmniAiConversionStore.Sha256Hex(Encoding.ASCII.GetBytes("abc")));
        }
    }
}
