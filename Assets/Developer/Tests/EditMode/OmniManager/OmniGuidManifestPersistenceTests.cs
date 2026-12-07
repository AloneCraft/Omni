using System;
using System.IO;
using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>GUID manifestの非Asset化と保存失敗契約を検証します。</summary>
    [TestFixture]
    public sealed class OmniGuidManifestPersistenceTests
    {
        private const string TestRoot = "Temp/OmniTests/GuidManifestPersistence";
        private const string GeneratedPath = "Assets/Radial/User/Test/Generated.shader";
        private const string GeneratedGuid = "0123456789abcdef0123456789abcdef";
        private const string SourceGuid = "fedcba9876543210fedcba9876543210";
        private string m_CanonicalPath;
        private string m_LegacyPath;

        [SetUp]
        public void SetUp()
        {
            Directory.CreateDirectory(Path.GetFullPath(TestRoot));
            m_CanonicalPath = TestRoot + "/ProjectSettings/Omni/Generated.manifest.json";
            m_LegacyPath = TestRoot + "/Assets/Radial/Generated.manifest.json";
            DeleteIfExists(m_CanonicalPath);
            DeleteIfExists(m_LegacyPath);
            OmniGuidManifest.SetManifestPathsForTests(m_CanonicalPath, m_LegacyPath);
            OmniGuidManifest.SetPersistenceFailureForTests(null);
        }

        [TearDown]
        public void TearDown()
        {
            OmniGuidManifest.SetPersistenceFailureForTests(null);
            OmniGuidManifest.SetManifestPathsForTests(null, null);
            string fullRoot = Path.GetFullPath(TestRoot);
            if (Directory.Exists(fullRoot))
            {
                Directory.Delete(fullRoot, true);
            }
        }

        [Test]
        public void LegacyManifest_FirstLoadMigratesToCanonicalWithoutChangingLegacy()
        {
            string legacyJson = CreateLegacyJson();
            WriteFile(m_LegacyPath, legacyJson);
            Assert.That(OmniGuidManifest.HasEntry(GeneratedPath), Is.True);
            Assert.That(OmniGuidManifest.HasPendingChanges, Is.True);
            OmniGuidManifest.SaveResult result = OmniGuidManifest.SaveIfDirty(
                OmniGuidManifest.SaveIntent.BestEffortMetadata);
            Assert.That(result.Status, Is.EqualTo(OmniGuidManifest.SaveStatus.Saved));
            Assert.That(File.Exists(Path.GetFullPath(m_CanonicalPath)), Is.True);
            Assert.That(File.ReadAllText(Path.GetFullPath(m_LegacyPath)), Is.EqualTo(legacyJson));
            string canonicalJson = File.ReadAllText(Path.GetFullPath(m_CanonicalPath));
            StringAssert.Contains(GeneratedPath, canonicalJson);
            StringAssert.Contains(GeneratedGuid, canonicalJson);
            StringAssert.Contains(SourceGuid, canonicalJson);
            StringAssert.Contains("123456", canonicalJson);
            StringAssert.Contains("Source Asset", canonicalJson);
        }

        [Test]
        public void BestEffortSave_IoFailureIsDeferredAndCanBeRetried()
        {
            WriteFile(m_LegacyPath, CreateLegacyJson());
            Assert.That(OmniGuidManifest.HasEntry(GeneratedPath), Is.True);
            OmniGuidManifest.SetPersistenceFailureForTests(_ =>
                new IOException("Win32 IO returned 1224."));
            OmniGuidManifest.SaveResult deferred = OmniGuidManifest.SaveIfDirty(
                OmniGuidManifest.SaveIntent.BestEffortMetadata);
            Assert.That(deferred.Status, Is.EqualTo(OmniGuidManifest.SaveStatus.Deferred));
            Assert.That(deferred.FailureKind, Is.EqualTo(OmniGuidManifest.SaveFailureKind.Io));
            Assert.That(deferred.Reason, Does.Contain("1224"));
            Assert.That(OmniGuidManifest.HasPendingChanges, Is.True);
            Assert.That(File.Exists(Path.GetFullPath(m_CanonicalPath)), Is.False);
            OmniGuidManifest.SetPersistenceFailureForTests(null);
            OmniGuidManifest.SaveResult retried = OmniGuidManifest.SaveIfDirty(
                OmniGuidManifest.SaveIntent.BestEffortMetadata);
            Assert.That(retried.Status, Is.EqualTo(OmniGuidManifest.SaveStatus.Saved));
            Assert.That(OmniGuidManifest.HasPendingChanges, Is.False);
        }

        [Test]
        public void AtomicReplacement_IoFailureKeepsPreviousCanonicalAndRemovesTemporaryFile()
        {
            WriteFile(m_LegacyPath, CreateLegacyJson());
            Assert.That(OmniGuidManifest.HasEntry(GeneratedPath), Is.True);
            const string previousCanonical = "{\n  \"version\": 2,\n  \"entries\": []\n}";
            WriteFile(m_CanonicalPath, previousCanonical);
            OmniGuidManifest.SetPersistenceFailureForTests(_ =>
                new IOException("Win32 IO returned 1224."));

            OmniGuidManifest.SaveResult result = OmniGuidManifest.SaveIfDirty(
                OmniGuidManifest.SaveIntent.BestEffortMetadata);

            Assert.That(result.Status, Is.EqualTo(OmniGuidManifest.SaveStatus.Deferred));
            Assert.That(
                File.ReadAllText(Path.GetFullPath(m_CanonicalPath)),
                Is.EqualTo(previousCanonical));
            string directory = Path.GetDirectoryName(Path.GetFullPath(m_CanonicalPath));
            Assert.That(
                Directory.GetFiles(directory, "Generated.manifest.json.tmp.*"),
                Is.Empty);
        }

        [Test]
        public void RequiredSave_IoFailureIsFailedAndRemainsPending()
        {
            WriteFile(m_LegacyPath, CreateLegacyJson());
            Assert.That(OmniGuidManifest.HasEntry(GeneratedPath), Is.True);
            OmniGuidManifest.SetPersistenceFailureForTests(_ =>
                new IOException("Win32 IO returned 1224."));
            OmniGuidManifest.SaveResult result = OmniGuidManifest.SaveIfDirty(
                OmniGuidManifest.SaveIntent.RequiredForTransaction);
            Assert.That(result.Status, Is.EqualTo(OmniGuidManifest.SaveStatus.Failed));
            Assert.That(result.FailureKind, Is.EqualTo(OmniGuidManifest.SaveFailureKind.Io));
            Assert.That(OmniGuidManifest.HasPendingChanges, Is.True);
        }

        [Test]
        public void RequiredConverterSave_IoFailureThrowsAndRemainsPending()
        {
            WriteFile(m_LegacyPath, CreateLegacyJson());
            Assert.That(OmniGuidManifest.HasEntry(GeneratedPath), Is.True);
            OmniGuidManifest.SetPersistenceFailureForTests(_ =>
                new IOException("Win32 IO returned 1224."));

            IOException exception = Assert.Throws<IOException>(
                () => RadialMaterialConverter.SaveGuidManifest());

            StringAssert.Contains("1224", exception.Message);
            Assert.That(OmniGuidManifest.HasPendingChanges, Is.True);
        }

        [Test]
        public void BackfillSourceIds_DoesNotPersistManifest()
        {
            WriteFile(m_LegacyPath, CreateLegacyJson());
            Assert.That(OmniGuidManifest.HasEntry(GeneratedPath), Is.True);
            RadialSourceResolver.BackfillResult result = RadialSourceResolver.BackfillSourceIds();
            Assert.That(result.Filled, Is.Zero);
            Assert.That(result.Unresolved, Is.Zero);
            Assert.That(File.Exists(Path.GetFullPath(m_CanonicalPath)), Is.False);
            Assert.That(OmniGuidManifest.HasPendingChanges, Is.True);
        }

        [Test]
        public void RenameEntry_MovesRecordToNewPathKeepingGuidAndSourceInfo()
        {
            const string newPath = "Assets/Radial/Packages/Test/Generated.shader";
            WriteFile(m_LegacyPath, CreateLegacyJson());
            Assert.That(OmniGuidManifest.HasEntry(GeneratedPath), Is.True);

            Assert.That(OmniGuidManifest.RenameEntry(GeneratedPath, newPath), Is.True);
            Assert.That(OmniGuidManifest.HasEntry(GeneratedPath), Is.False);
            Assert.That(OmniGuidManifest.HasEntry(newPath), Is.True);
            Assert.That(OmniGuidManifest.TryGetSourceGuid(newPath, out string sourceGuid), Is.True);
            Assert.That(sourceGuid, Is.EqualTo(SourceGuid));

            OmniGuidManifest.SaveIfDirty(OmniGuidManifest.SaveIntent.BestEffortMetadata);
            string canonicalJson = File.ReadAllText(Path.GetFullPath(m_CanonicalPath));
            StringAssert.Contains(newPath, canonicalJson);
            StringAssert.Contains(GeneratedGuid, canonicalJson);
            StringAssert.DoesNotContain(GeneratedPath, canonicalJson);
        }

        [Test]
        public void RenameEntry_RefusesWhenTargetAlreadyHasADifferentRecord()
        {
            const string other = "Assets/Radial/Packages/Test/Other.shader";
            string json = CreateLegacyJson().Replace(
                "  ]\n}",
                "    ,{\n      \"path\": \"" + other + "\",\n      \"guid\": \"00000000000000000000000000000001\"\n    }\n  ]\n}");
            WriteFile(m_LegacyPath, json);
            Assert.That(OmniGuidManifest.HasEntry(GeneratedPath), Is.True);
            Assert.That(OmniGuidManifest.HasEntry(other), Is.True);

            Assert.That(OmniGuidManifest.RenameEntry(GeneratedPath, other), Is.False,
                "別の GUID を持つ記録を上書きしてはいけない。");
            Assert.That(OmniGuidManifest.HasEntry(GeneratedPath), Is.True);
            Assert.That(OmniGuidManifest.RenameEntry("Assets/Radial/User/None.shader", other), Is.False);
        }

        private static string CreateLegacyJson()
        {
            return "{\n" +
                   "  \"version\": 2,\n" +
                   "  \"entries\": [\n" +
                   "    {\n" +
                   "      \"path\": \"" + GeneratedPath + "\",\n" +
                   "      \"guid\": \"" + GeneratedGuid + "\",\n" +
                   "      \"sourceGuid\": \"" + SourceGuid + "\",\n" +
                   "      \"sourceLocalId\": 123456,\n" +
                   "      \"sourceName\": \"Source Asset\"\n" +
                   "    }\n" +
                   "  ]\n" +
                   "}";
        }

        private static void WriteFile(string path, string contents)
        {
            string fullPath = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath) ?? ".");
            File.WriteAllText(fullPath, contents);
        }

        private static void DeleteIfExists(string path)
        {
            string fullPath = Path.GetFullPath(path);
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }
    }
}
