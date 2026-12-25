using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;
using Omni.Converter;
using Omni.Converter.Guarantees;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 変換保証の指紋（正規化・鍵・合成・約束の版・雛形の組）が、機械や配置や改行によらず同じ値になり、
    /// 内容が変われば変わることを確かめます。保証表の行はこの値で照合するので、ここが揺れると表が使えません。
    /// </summary>
    [TestFixture]
    public class OmniFingerprintTests
    {
        private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string HashB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        private string _tempDirectory;

        [SetUp]
        public void SetUp()
        {
            OmniSourceFingerprints.ClearCachesForTests();
            _tempDirectory = Path.Combine(Path.GetTempPath(), "OmniFingerprintTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDirectory);
        }

        [TearDown]
        public void TearDown()
        {
            OmniSourceFingerprints.ClearCachesForTests();
            if (Directory.Exists(_tempDirectory)) Directory.Delete(_tempDirectory, true);
        }

        [Test]
        public void Normalize_CrLfCrBom_SameHash()
        {
            string lf = OmniFingerprintText.HashText("a\nb\nc\n");
            Assert.AreEqual(lf, OmniFingerprintText.HashText("a\r\nb\r\nc\r\n"));
            Assert.AreEqual(lf, OmniFingerprintText.HashText("a\rb\rc\r"));
            Assert.AreEqual(lf, OmniFingerprintText.HashText("\uFEFFa\r\nb\rc\n"));
            Assert.AreNotEqual(lf, OmniFingerprintText.HashText("a\nb\nc"), "末尾の改行の有無は内容の違いです。");
            Assert.AreNotEqual(lf, OmniFingerprintText.HashText("a \nb\nc\n"), "空白は正規化しません。");

            string bomFile = WriteTemp("bom.hlsl", "a\r\nb\rc\n", new UTF8Encoding(true));
            string lfFile = WriteTemp("lf.hlsl", "a\nb\nc\n", new UTF8Encoding(false));
            Assert.IsTrue(OmniFingerprintText.TryHashFile(bomFile, false, out string bomHash, out string error), error);
            Assert.IsTrue(OmniFingerprintText.TryHashFile(lfFile, false, out string lfHash, out error), error);
            Assert.AreEqual(lf, bomHash);
            Assert.AreEqual(lf, lfHash);
        }

        [Test]
        public void HashText_KnownVectors()
        {
            Assert.AreEqual("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
                OmniFingerprintText.HashText(string.Empty));
            Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                OmniFingerprintText.HashText("abc"));
            Assert.AreEqual(OmniFingerprintText.HashText(string.Empty), OmniFingerprintText.HashText(null));
        }

        [Test]
        public void HashText_LfNoBom_EqualsAcknowledgementHash()
        {
            // 確認済みの表は ComputeContentHash の値を持つので、LF で BOM の無い本文では同じ値でなければなりません。
            foreach (string text in new[] { "", "{\n  \"m_Name\": \"日本語\"\n}\n", "a\r\nb\r\n" })
            {
                Assert.AreEqual(OmniRadialGraphWarningAcknowledgements.ComputeContentHash(text),
                    OmniFingerprintText.HashText(text), text);
            }
        }

        [Test]
        public void OmniRoot_AssetsAndPackage_SameOutputHash()
        {
            const string development = "#include \"Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl\"\n" +
                "#include \"Assets/OmniObs/Other.hlsl\"\n";
            const string package = "#include \"Packages/com.alonecraft.omni/Runtime/Sharders/RadialInject.hlsl\"\n" +
                "#include \"Assets/OmniObs/Other.hlsl\"\n";

            Assert.IsTrue(OmniFingerprintText.TryNormalizeOmniRoot(development, "Assets/Omni/Core", out string fromDevelopment));
            Assert.IsTrue(OmniFingerprintText.TryNormalizeOmniRoot(package, "Packages/" + OmniProductPaths.PackageName,
                out string fromPackage));
            Assert.AreEqual(fromDevelopment, fromPackage);
            StringAssert.Contains("{omni}/Runtime/Sharders/RadialInject.hlsl", fromDevelopment);
            StringAssert.Contains("Assets/OmniObs/Other.hlsl", fromDevelopment, "根の続きが区切りでないパスは置き換えません。");
            Assert.AreEqual(OmniFingerprintText.HashText(fromDevelopment), OmniFingerprintText.HashText(fromPackage));

            // ファイルからは、この環境の根で置き換えた値になります。
            string generated = WriteTemp("generated.shader",
                "#include \"" + OmniProductPaths.Root + "/Runtime/Sharders/RadialInject.hlsl\"\r\n",
                new UTF8Encoding(false));
            Assert.IsTrue(OmniFingerprintText.TryHashFile(generated, true, out string replaced, out string error), error);
            Assert.AreEqual(OmniFingerprintText.HashText("#include \"{omni}/Runtime/Sharders/RadialInject.hlsl\"\n"), replaced);
            Assert.IsTrue(OmniFingerprintText.TryHashFile(generated, false, out string raw, out error), error);
            Assert.AreNotEqual(replaced, raw);
        }

        [Test]
        public void OmniRootToken_InInput_Fails()
        {
            Assert.IsFalse(OmniFingerprintText.TryNormalizeOmniRoot("#include \"{omni}/X.hlsl\"\n", "Assets/Omni/Core",
                out string result));
            Assert.IsNull(result);
            Assert.IsFalse(OmniFingerprintText.TryNormalizeOmniRoot("x", "", out result), "根が無ければ置き換えられません。");

            string file = WriteTemp("token.hlsl", "// {omni}/X.hlsl\n", new UTF8Encoding(false));
            Assert.IsFalse(OmniFingerprintText.TryHashFile(file, true, out string hash, out string error));
            Assert.IsNull(hash);
            Assert.IsFalse(string.IsNullOrEmpty(error));
            Assert.IsTrue(OmniFingerprintText.TryHashFile(file, false, out hash, out error), "元の本文は置き換えないので取れます。");

            Assert.IsFalse(OmniFingerprintText.TryHashFile(Path.Combine(_tempDirectory, "missing.hlsl"), false,
                out hash, out error));
        }

        [Test]
        public void LogicalKey_PackagesOmniRadialAsset()
        {
            AssertKey("Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl", null,
                "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl");
            AssertKey("Packages\\com.unity.render-pipelines.universal\\Shaders\\..\\ShaderLibrary\\./Core.hlsl", null,
                "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl");
            AssertKey(OmniProductPaths.Root + "/Runtime/Sharders/RadialInject.hlsl", null,
                "omni:Runtime/Sharders/RadialInject.hlsl");
            AssertKey("Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl", null,
                "Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl");
            AssertKey("Assets/SharedAssets/TextMeshPro/Shaders/SDFFunctions.hlsl", "Assets/SharedAssets/TextMeshPro/Shaders",
                "asset:SDFFunctions.hlsl");
            AssertKey("Assets/Fonts/TMP/Shaders/Sub/SDFFunctions.hlsl", "Assets/Fonts/TMP/Shaders/",
                "asset:Sub/SDFFunctions.hlsl");
            AssertKey("Assets/Radial/User/X.shadergraph", "Assets/Elsewhere", "Assets/Radial/User/X.shadergraph");
        }

        [Test]
        public void LogicalKey_AbsoluteOrLibrary_Fails()
        {
            AssertNoKey("C:/Users/someone/Project/Assets/X.hlsl", null);
            AssertNoKey("/home/someone/Project/Packages/com.x/X.hlsl", null);
            AssertNoKey("Library/PackageCache/com.unity.render-pipelines.universal@b0678dfc9e21/ShaderLibrary/Core.hlsl", null);
            AssertNoKey("Assets/SharedAssets/TextMeshPro/Shaders/SDFFunctions.hlsl", null);
            AssertNoKey("Assets/SharedAssets/Other/SDFFunctions.hlsl", "Assets/SharedAssets/TextMeshPro/Shaders");
            AssertNoKey("../Outside/X.hlsl", null);
            AssertNoKey(null, null);
            AssertNoKey(string.Empty, null);
        }

        [Test]
        public void Compose_OrderIndependent_KeySensitive()
        {
            var entries = new List<OmniFingerprintEntry>
            {
                File("Packages/com.x/B.hlsl", HashB),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.Unresolved, "Packages/com.y/Missing.hlsl", null),
                File("Packages/com.x/A.hlsl", HashA),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.Attribute, "format=x", null),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.Engine, "UnityCG.cginc", null),
            };

            OmniFingerprint forward = Compose(entries);
            var reversed = new List<OmniFingerprintEntry>(entries);
            reversed.Reverse();
            reversed.Add(File("Packages/com.x/A.hlsl", HashA));
            reversed.Add(new OmniFingerprintEntry(OmniFingerprintEntryKind.Engine, "UnityCG.cginc", null));
            OmniFingerprint backward = Compose(reversed);

            Assert.AreEqual(forward.Value, backward.Value, "順序と重複で値が変わってはいけません。");
            Assert.AreEqual(5, backward.Entries.Count);
            Assert.AreEqual("source", forward.Role);
            Assert.AreEqual("unit", forward.Kind);

            // 表に保存した値と照合するので、合成の文の形そのものが約束です。
            string canonical = "omni-fp/1\nrole=source\nkind=unit\n" +
                "A\tformat=x\n" +
                "E\tUnityCG.cginc\n" +
                "F\tPackages/com.x/A.hlsl\t" + HashA + "\n" +
                "F\tPackages/com.x/B.hlsl\t" + HashB + "\n" +
                "U\tPackages/com.y/Missing.hlsl\n";
            Assert.AreEqual(OmniFingerprintText.HashText(canonical), forward.Value);

            var renamed = new List<OmniFingerprintEntry>(entries);
            renamed[0] = File("Packages/com.x/b.hlsl", HashB);
            Assert.AreNotEqual(forward.Value, Compose(renamed).Value, "鍵は大小文字を区別します。");

            var rehashed = new List<OmniFingerprintEntry>(entries);
            rehashed[0] = File("Packages/com.x/B.hlsl", HashA);
            Assert.AreNotEqual(forward.Value, Compose(rehashed).Value);

            var retyped = new List<OmniFingerprintEntry>(entries);
            retyped[1] = new OmniFingerprintEntry(OmniFingerprintEntryKind.Engine, "Packages/com.y/Missing.hlsl", null);
            Assert.AreNotEqual(forward.Value, Compose(retyped).Value, "E と U は別の行です。");

            Assert.IsTrue(OmniFingerprint.TryCompose("output", "unit", entries, out OmniFingerprint output, out string error),
                error);
            Assert.AreNotEqual(forward.Value, output.Value, "役割が違えば値も違います。");
        }

        [Test]
        public void Compose_SameKeyDifferentHash_Fails()
        {
            var conflicting = new[] { File("Packages/com.x/A.hlsl", HashA), File("Packages/com.x/A.hlsl", HashB) };
            Assert.IsFalse(OmniFingerprint.TryCompose("source", "unit", conflicting, out OmniFingerprint fp, out string error));
            Assert.IsNull(fp);
            StringAssert.Contains("Packages/com.x/A.hlsl", error);

            Assert.IsFalse(OmniFingerprint.TryCompose("source", "unit",
                new[] { File("Packages/com.x/A.hlsl", HashA.ToUpperInvariant()) }, out fp, out error),
                "大文字の hex は指紋の形ではありません。");
            Assert.IsFalse(OmniFingerprint.TryCompose("source", "unit",
                new[] { new OmniFingerprintEntry(OmniFingerprintEntryKind.Attribute, "a\tb=c", null) }, out fp, out error));
        }

        [Test]
        public void Compose_TurkishCulture_SameValue()
        {
            var entries = new[]
            {
                File("Packages/com.x/I.hlsl", HashA),
                File("Packages/com.x/i.hlsl", HashB),
                File("Packages/com.x/ı.hlsl", HashA),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.Attribute, "title=Iİıi", null),
            };

            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            string invariant;
            string turkish;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                invariant = Compose(entries).Value;
                Thread.CurrentThread.CurrentCulture = new CultureInfo("tr-TR");
                turkish = Compose(entries).Value;
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }

            Assert.AreEqual(invariant, turkish);
        }

        [Test]
        public void ContractVersion_LineEndingInvariant_ChangesOnEdit()
        {
            string directory = Path.Combine(_tempDirectory, "Sharders");
            Directory.CreateDirectory(Path.Combine(directory, "Sub"));
            System.IO.File.WriteAllText(Path.Combine(directory, "RadialInject.hlsl"),
                "#include \"" + OmniProductPaths.Root + "/Runtime/Sharders/Sub/Warp.hlsl\"\r\nfloat a;\r\n",
                new UTF8Encoding(true));
            System.IO.File.WriteAllText(Path.Combine(directory, "Sub", "Warp.hlsl"), "float b;\r\n", new UTF8Encoding(false));
            System.IO.File.WriteAllText(Path.Combine(directory, "Notes.txt"), "not hlsl", new UTF8Encoding(false));

            Assert.IsTrue(OmniRadialContractVersion.TryCompute(directory, out OmniFingerprint crlf, out string error), error);
            CollectionAssert.AreEquivalent(
                new[] { "epoch=1", "omni:Runtime/Sharders/RadialInject.hlsl", "omni:Runtime/Sharders/Sub/Warp.hlsl" },
                crlf.Entries.Select(e => e.Key).ToArray());
            Assert.AreEqual("contract", crlf.Role);

            System.IO.File.WriteAllText(Path.Combine(directory, "RadialInject.hlsl"),
                "#include \"" + OmniProductPaths.Root + "/Runtime/Sharders/Sub/Warp.hlsl\"\nfloat a;\n",
                new UTF8Encoding(false));
            System.IO.File.WriteAllText(Path.Combine(directory, "Sub", "Warp.hlsl"), "float b;\n", new UTF8Encoding(false));
            Assert.IsTrue(OmniRadialContractVersion.TryCompute(directory, out OmniFingerprint lf, out error), error);
            Assert.AreEqual(crlf.Value, lf.Value, "改行と BOM の違いで約束の版が変わってはいけません。");

            // ファイルの hash は（長さ, 更新時刻）でキャッシュするので、1本目（"float b;\r\n"、10 バイト）と同じ長さの本文に
            // 同じ時刻の刻みで書き換えると、キャッシュが古い hash を返し得ます（時刻の刻みが粗いファイルシステムで不定に落ちる）。
            // 編集の検出をキャッシュの無効化の条件に依らずに確かめるため、どの版とも違う長さにします。
            System.IO.File.WriteAllText(Path.Combine(directory, "Sub", "Warp.hlsl"), "float b22;\n", new UTF8Encoding(false));
            Assert.IsTrue(OmniRadialContractVersion.TryCompute(directory, out OmniFingerprint edited, out error), error);
            Assert.AreNotEqual(lf.Value, edited.Value, "約束の本文を変えたら版も変わります。");

            Assert.IsFalse(OmniRadialContractVersion.TryCompute(Path.Combine(_tempDirectory, "Missing"), out _, out _));
            string empty = Path.Combine(_tempDirectory, "Empty");
            Directory.CreateDirectory(empty);
            Assert.IsFalse(OmniRadialContractVersion.TryCompute(empty, out _, out _), "HLSL の無い約束は版にしません。");

            // 本体の約束そのものも取れて、鍵は本体からの相対だけです。
            Assert.IsTrue(OmniRadialContractVersion.TryCompute(out OmniFingerprint shipped, out error), error);
            OmniFingerprintEntry[] files = shipped.Entries.Where(e => e.Kind == OmniFingerprintEntryKind.File).ToArray();
            Assert.Greater(files.Length, 0);
            foreach (OmniFingerprintEntry file in files)
                StringAssert.StartsWith("omni:Runtime/Sharders/", file.Key);
            CollectionAssert.Contains(files.Select(e => e.Key).ToArray(), "omni:Runtime/Sharders/RadialInject.hlsl");
        }

        [Test]
        public void TemplateSet_ShaderGraph_StableAndContainsVaryings()
        {
            Assert.IsTrue(OmniSourceFingerprints.TryTemplateSet(OmniTemplateSets.ShaderGraph17_6, out OmniFingerprint first,
                out string error), error);
            OmniSourceFingerprints.ClearCachesForTests();
            Assert.IsTrue(OmniSourceFingerprints.TryTemplateSet(OmniTemplateSets.ShaderGraph17_6, out OmniFingerprint second,
                out error), error);
            Assert.AreEqual(first.Value, second.Value);

            string[] keys = first.Entries.Select(e => e.Key).ToArray();
            CollectionAssert.Contains(keys,
                "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl");
            CollectionAssert.Contains(keys, "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl");
            Assert.IsTrue(OmniTemplateSets.TryGetDefinition(OmniTemplateSets.ShaderGraph17_6,
                out IReadOnlyList<string> roots, out _));
            foreach (OmniFingerprintEntry entry in first.Entries)
            {
                Assert.AreEqual(OmniFingerprintEntryKind.File, entry.Kind, entry.Key);
                Assert.IsTrue(roots.Any(root => entry.Key.StartsWith(root + "/", StringComparison.Ordinal)), entry.Key);
                Assert.IsFalse(entry.Key.EndsWith(".meta", StringComparison.OrdinalIgnoreCase), entry.Key);
                Assert.IsFalse(entry.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase), entry.Key);
                Assert.IsFalse(entry.Key.Contains("@"), "鍵にパッケージの hash を入れてはいけません: " + entry.Key);
            }

            // VFX の出力も URP の ShaderLibrary を include するので、VFX の組にも入っていなければなりません。
            Assert.IsTrue(OmniSourceFingerprints.TryVfxSource(OmniTemplateSets.Vfx17_6, 7, out OmniFingerprint vfx, out error),
                error);
            CollectionAssert.Contains(vfx.Entries.Select(e => e.Key).ToArray(),
                "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl");
            Assert.IsTrue(OmniSourceFingerprints.TryVfxSource(OmniTemplateSets.Vfx17_6, 8, out OmniFingerprint nextSchema,
                out error), error);
            Assert.AreNotEqual(vfx.Value, nextSchema.Value);
            Assert.AreEqual(OmniSourceFingerprints.VfxOutput(7).Value, OmniSourceFingerprints.VfxOutput(7).Value);
            Assert.AreNotEqual(OmniSourceFingerprints.VfxOutput(7).Value, OmniSourceFingerprints.VfxOutput(8).Value);

            Assert.IsFalse(OmniSourceFingerprints.TryTemplateSet("unknown", out _, out _));
        }

        [Test]
        public void VfxOutputTypes_SkipsSubOutput()
        {
            const string vfx =
                "--- !u!114 &1\r\nMonoBehaviour:\r\n" +
                "  m_EditorClassIdentifier: Unity.VisualEffectGraph.Editor::UnityEditor.VFX.VFXPlanarPrimitiveOutput\r\n" +
                "--- !u!114 &2\nMonoBehaviour:\n" +
                "  m_EditorClassIdentifier: Unity.RenderPipelines.Universal.Editor::UnityEditor.VFX.URP.VFXURPSubOutput\n" +
                "  m_EditorClassIdentifier: Unity.RenderPipelines.Universal.Editor::UnityEditor.VFX.URP.VFXURPLitMeshOutput\n" +
                "  m_EditorClassIdentifier: Unity.VisualEffectGraph.Editor::UnityEditor.VFX.VFXBasicCubeOutput\n" +
                "  m_EditorClassIdentifier: Unity.VisualEffectGraph.Editor::UnityEditor.VFX.VFXPlanarPrimitiveOutput\n" +
                "  m_EditorClassIdentifier: Unity.VisualEffectGraph.Editor::UnityEditor.VFX.Block.Orient\n" +
                "  m_EditorClassIdentifier: Unity.VisualEffectGraph.Editor::UnityEditor.VFX.VFXDataParticle\n" +
                "  m_EditorClassIdentifier: \n";

            CollectionAssert.AreEqual(
                new[]
                {
                    "UnityEditor.VFX.URP.VFXURPLitMeshOutput",
                    "UnityEditor.VFX.VFXBasicCubeOutput",
                    "UnityEditor.VFX.VFXPlanarPrimitiveOutput",
                },
                OmniSourceFingerprints.ParseVfxOutputTypes(vfx).ToArray());
            CollectionAssert.IsEmpty(OmniSourceFingerprints.ParseVfxOutputTypes(string.Empty));

            Assert.IsFalse(OmniSourceFingerprints.TryVfxOutputTypes("Assets/Radial/DoesNotExist.vfx", out _, out string error));
            Assert.IsFalse(string.IsNullOrEmpty(error));
        }

        private string WriteTemp(string name, string text, Encoding encoding)
        {
            string path = Path.Combine(_tempDirectory, name);
            System.IO.File.WriteAllText(path, text, encoding);
            return path;
        }

        private static OmniFingerprintEntry File(string key, string hash)
        {
            return new OmniFingerprintEntry(OmniFingerprintEntryKind.File, key, hash);
        }

        private static OmniFingerprint Compose(IEnumerable<OmniFingerprintEntry> entries)
        {
            Assert.IsTrue(OmniFingerprint.TryCompose("source", "unit", entries, out OmniFingerprint fp, out string error),
                error);
            return fp;
        }

        private static void AssertKey(string path, string assetBase, string expected)
        {
            Assert.IsTrue(OmniLogicalKey.TryFromAssetPath(path, assetBase, out string key, out string error), error);
            Assert.AreEqual(expected, key, path);
        }

        private static void AssertNoKey(string path, string assetBase)
        {
            Assert.IsFalse(OmniLogicalKey.TryFromAssetPath(path, assetBase, out string key, out string error), path);
            Assert.IsNull(key);
            Assert.IsFalse(string.IsNullOrEmpty(error), path);
        }
    }
}
