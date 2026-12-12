using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    public sealed class MaterialRecoveryTests
    {
        private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

        [Test]
        public void LineEndings_PreserveEditsAndMixedOriginalWhenUnchanged()
        {
            byte[] original=Bytes("first\r\nsecond\n"), saved=Bytes("first\nsecond\n");
            Assert.That(MaterialTextLineEndings.TryRestoreOriginal(original,saved,out var restored),Is.True);
            Assert.That(restored,Is.EqualTo(original));
            Assert.That(MaterialTextLineEndings.TryRestoreOriginal(original,Bytes("user edit\n"),out _),Is.False);
            Assert.That(MaterialTextLineEndings.TryRestoreOriginal(Bytes("original\r\n"),Bytes("edited\n"),out var edited),Is.True);
            Assert.That(Encoding.UTF8.GetString(edited),Is.EqualTo("edited\r\n"));
        }

        [Test]
        public void LegacyMaterial_OnlyTheObservedSerializationUpgradeRestoresOriginalBytes()
        {
            const string originalText =
                "%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  serializedVersion: 6\n" +
                "  m_ShaderKeywords: _CLEARCOAT _NORMALMAP\n  m_SavedProperties:\n" +
                "    serializedVersion: 3\n    m_Floats:\n    - _Smoothness: 0.5\n";
            const string upgraded =
                "%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  serializedVersion: 8\n" +
                "  m_Parent: {fileID: 0}\n  m_ModifiedSerializedProperties: 0\n" +
                "  m_ValidKeywords:\n  - _CLEARCOAT\n  - _NORMALMAP\n  m_InvalidKeywords: []\n" +
                "  m_LockedProperties: \n  m_SavedProperties:\n    serializedVersion: 3\n" +
                "    m_Ints: []\n    m_Floats:\n    - _Smoothness: 0.5\n" +
                "  m_BuildTextureStacks: []\n  m_AllowLocking: 1\n";
            byte[] original=Bytes(originalText.Replace("\n","\r\n"));
            Assert.That(MaterialTextLineEndings.TryRestoreOriginal(original,Bytes(upgraded),out var restored),Is.True);
            Assert.That(restored,Is.EqualTo(original));

            foreach(string edited in new[]{
                upgraded.Replace("_Smoothness: 0.5","_Smoothness: 0.75"),
                upgraded.Replace("- _NORMALMAP","- _OCCLUSIONMAP"),
                upgraded.Replace("m_AllowLocking: 1","m_AllowLocking: 0"),
                upgraded+"--- !u!114 &2\nMonoBehaviour:\n  version: 2\n",
            }){
                Assert.That(MaterialTextLineEndings.TryRestoreOriginal(original,Bytes(edited),out var preserved),Is.True);
                Assert.That(preserved,Is.EqualTo(Bytes(edited.Replace("\n","\r\n"))));
            }
        }

        [Test]
        public void Write_RestoresMaterialAtLongWindowsPath()
        {
            if (Path.DirectorySeparatorChar != '\\') Assert.Ignore("Exercises the Windows Unity Mono path boundary.");
            string root = Path.GetFullPath(Path.Combine("Temp", "OmniMaterialRecoveryTests", Guid.NewGuid().ToString("N")));
            string parent = Path.Combine(root, new string('x', Math.Max(1, 241 - root.Length)));
            Directory.CreateDirectory(RecoverableFileWrite.GetIoPath(parent));
            string target = Path.Combine(parent, "material-with-a-long-file-name.mat");
            string backup = Path.Combine(parent, "material-with-a-long-file-name.journal");
            string targetIoPath = RecoverableFileWrite.GetIoPath(target);
            byte[] original = Bytes("first\r\n"), saved = Bytes("first\n");
            try
            {
                Assert.That(target.Length, Is.GreaterThanOrEqualTo(260));
                File.WriteAllBytes(targetIoPath, saved);
                RecoverableFileWrite.Replace(target, saved, original, backup, Guid.NewGuid());
                Assert.That(File.ReadAllBytes(targetIoPath), Is.EqualTo(original));
                Assert.That(File.Exists(RecoverableFileWrite.GetIoPath(backup)), Is.False);
            }
            finally
            {
                File.Delete(targetIoPath);
                File.Delete(RecoverableFileWrite.GetIoPath(backup));
                Directory.Delete(RecoverableFileWrite.GetIoPath(parent));
                Directory.Delete(RecoverableFileWrite.GetIoPath(root));
            }
        }

        [Test]
        public void Write_RejectsChangedTargetAndRollsBackFailure()
        {
            string root=Path.GetFullPath(Path.Combine("Temp","OmniMaterialRecoveryTests",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root);
            string target=Path.Combine(root,"material.mat"), backup=Path.Combine(root,"recovery.bin");
            var id=Guid.NewGuid();
            try
            {
                File.WriteAllBytes(target,Bytes("user edit\n"));
                Assert.That(()=>RecoverableFileWrite.Replace(target,Bytes("stale\n"),Bytes("replacement\r\n"),backup,id),Throws.TypeOf<InvalidOperationException>());
                Assert.That(File.ReadAllBytes(target),Is.EqualTo(Bytes("user edit\n")));
                Assert.That(()=>RecoverableFileWrite.Replace(target,Bytes("user edit\n"),Bytes("replacement\r\n"),backup,id,(file,data)=>{ file.WriteByte(42); throw new IOException("injected failure"); }),Throws.TypeOf<IOException>());
                Assert.That(File.ReadAllBytes(target),Is.EqualTo(Bytes("user edit\n")));
                Assert.That(File.Exists(backup),Is.False);
            }
            finally
            {
                if(File.Exists(target)) File.Delete(target);
                if(File.Exists(backup)) File.Delete(backup);
                if(Directory.Exists(root)) Directory.Delete(root);
            }
        }

        [Test]
        public void Journal_RejectsCorruptionAndDoesNotAuthorizeChangedTarget()
        {
            string target=Path.GetFullPath(Path.Combine("Temp","material.mat"));
            var id=Guid.NewGuid(); byte[] before=Bytes("before\n"), after=Bytes("before\r\n");
            byte[] encoded=RecoveryJournal.Encode(target,id,before,after);
            var record=RecoveryJournal.Decode(encoded);
            Assert.That(RecoveryJournal.Classify(record,target,id,before),Is.EqualTo(RecoveryJournal.RecoveryState.OriginalIntact));
            Assert.That(RecoveryJournal.Classify(record,target,id,after),Is.EqualTo(RecoveryJournal.RecoveryState.ReplacementComplete));
            Assert.That(RecoveryJournal.Classify(record,target,id,Bytes("later user edit")),Is.EqualTo(RecoveryJournal.RecoveryState.NeedsReview));
            Assert.That(RecoveryJournal.Classify(record,target,Guid.NewGuid(),before),Is.EqualTo(RecoveryJournal.RecoveryState.IdentityMismatch));
            encoded[12]^=1;
            Assert.That(()=>RecoveryJournal.Decode(encoded),Throws.TypeOf<InvalidDataException>());
        }
    }
}
