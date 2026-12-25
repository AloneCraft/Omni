using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>対数用の VFX の写しの、置き場所・GUID・印・状態の決め方を固定します（資産は作りません）。</summary>
    public sealed class OmniVfxCopyLedgerTests
    {
        private const string SourceGuid = "0123456789abcdef0123456789abcdef";
        private const string Environment = "11111111111111111111111111111111";
        private const string Text = "%YAML 1.1\n";

        private static OmniVfxCopyLedger.Stamp StampOf(string text, string environment = Environment) =>
            new OmniVfxCopyLedger.Stamp(SourceGuid, environment, OmniVfxCopyLedger.Hash(text));

        [TestCase("Assets/Game/Rain.vfx", "Assets/Radial/Project/Game/Rain.vfx")]
        [TestCase("Packages/com.example/Rain.vfx", "Assets/Radial/Packages/com.example/Rain.vfx")]
        [TestCase("Assets/Game/Soft.shadergraph", "Assets/Radial/VfxGraphs/Project/Game/Soft.shadergraph")]
        [TestCase("Packages/com.example/Soft.shadersubgraph", "Assets/Radial/VfxGraphs/Packages/com.example/Soft.shadersubgraph")]
        [TestCase("Assets/Resources/Fx/Hit.vfx", "Assets/Radial/Project/Resources_Omni/Fx/Hit.vfx")]
        [TestCase("Assets/Resources_Omni/Fx/Hit.vfx", "Assets/Radial/Project/Resources_Omni_Omni/Fx/Hit.vfx")]
        [TestCase("Assets/A/resources/Resources/Hit.vfx", "Assets/Radial/Project/A/resources_Omni/Resources_Omni/Hit.vfx")]
        [TestCase("Assets/MyResources/Resources.vfx", "Assets/Radial/Project/MyResources/Resources.vfx")]
        [TestCase("Packages/com.example/Resources/Soft.shadergraph", "Assets/Radial/VfxGraphs/Packages/com.example/Resources_Omni/Soft.shadergraph")]
        public void 写しは元と別の場所に置く(string source, string expected)
        {
            Assert.That(OmniVfxCopyLedger.GetCopyPath(source), Is.EqualTo(expected));
            Assert.That(OmniVfxCopyLedger.IsCopyPath(expected), Is.True);
            Assert.That(OmniVfxCopyLedger.IsCopyPath(source), Is.False);
        }

        [Test]
        public void Mesh用の変換物は写しとみなさない() =>
            Assert.That(OmniVfxCopyLedger.IsCopyPath("Assets/Radial/User/Game/Soft.shadergraph"), Is.False);

        [Test]
        public void 写しのGUIDは元のGUIDだけで決まる()
        {
            string guid = OmniVfxCopyLedger.GetCopyGuid(SourceGuid);
            // 使う人の場面は写しをこの GUID で参照します。決め方を変えると参照が切れるので、値を固定します。
            Assert.That(guid, Is.EqualTo(OmniVfxCopyLedger.Hash("omni-vfx-copy|" + SourceGuid)));
            Assert.That(guid, Does.Match("^[0-9a-f]{32}$").And.Not.EqualTo(SourceGuid));
            Assert.That(OmniVfxCopyLedger.GetCopyGuid("f" + SourceGuid.Substring(1)), Is.Not.EqualTo(guid));
        }

        [Test]
        public void 印は取り込みの設定を変えずに付ける()
        {
            string source = "fileFormatVersion: 2\r\nguid: " + SourceGuid + "\r\nVisualEffectImporter:\r\n  externalObjects: {}\r\n" +
                "  useAsTemplate: 1\r\n  template:\r\n    name: \r\n  userData: mine\r\n  assetBundleName: effects\r\n  assetBundleVariant: hd\r\n";
            string copyGuid = OmniVfxCopyLedger.GetCopyGuid(SourceGuid);
            OmniVfxCopyLedger.Stamp stamp = StampOf(Text);

            string meta = OmniVfxCopyLedger.CreateMeta(source, copyGuid, stamp);

            Assert.That(meta, Is.EqualTo("fileFormatVersion: 2\nguid: " + copyGuid + "\nVisualEffectImporter:\n  externalObjects: {}\n" +
                "  useAsTemplate: 0\n  template:\n    name: \n  userData: " + stamp + "\n  assetBundleName: \n  assetBundleVariant: \n"));
            Assert.That(OmniVfxCopyLedger.TryParseStamp(meta, out OmniVfxCopyLedger.Stamp read), Is.True);
            Assert.That(read.ToString(), Is.EqualTo(stamp.ToString()));
            Assert.That(OmniVfxCopyLedger.TryParseStamp(source, out _), Is.False);
        }

        [Test]
        public void 作り直しでは写しのAssetBundleの割り当てとラベルを引き継ぐ()
        {
            string Meta(string guid, string labels, string userData, string bundle) => "fileFormatVersion: 2\nguid: " + guid + "\n" + labels +
                "VisualEffectImporter:\n  userData: " + userData + "\n  assetBundleName: " + bundle + "\n  assetBundleVariant: \n";
            string source = Meta(SourceGuid, "labels:\n- Source\n", string.Empty, "source"), copyGuid = OmniVfxCopyLedger.GetCopyGuid(SourceGuid);
            OmniVfxCopyLedger.Stamp stamp = StampOf(Text);
            string mine = Meta(copyGuid, "labels:\n- Mine$1\n- Two\n", stamp.ToString(), "fx");

            Assert.That(OmniVfxCopyLedger.CreateMeta(source, copyGuid, stamp, mine), Is.EqualTo(mine));
            Assert.That(OmniVfxCopyLedger.CreateMeta(source, copyGuid, stamp, Meta(copyGuid, string.Empty, stamp.ToString(), string.Empty)),
                Is.EqualTo(Meta(copyGuid, string.Empty, stamp.ToString(), string.Empty)), "外したラベルは戻さない");
            string first = Meta(copyGuid, "labels:\n- Source\n", stamp.ToString(), string.Empty);
            Assert.That(OmniVfxCopyLedger.CreateMeta(source, copyGuid, stamp), Is.EqualTo(first));
            Assert.That(OmniVfxCopyLedger.CreateMeta(source, copyGuid, stamp, Meta(copyGuid, string.Empty, "other", "fx")), Is.EqualTo(first),
                "Omni の印が無い .meta は使わない");
        }

        [Test]
        public void 中身と印から状態を決める()
        {
            const string changed = Text + "changed\n";
            OmniVfxCopyLedger.Stamp stamp = StampOf(Text), none = default;

            Assert.That(OmniVfxCopyLedger.Judge(null, false, none, Text, Environment), Is.EqualTo(OmniVfxCopyState.Missing));
            Assert.That(OmniVfxCopyLedger.Judge(Text, true, stamp, Text, Environment), Is.EqualTo(OmniVfxCopyState.Current));
            Assert.That(OmniVfxCopyLedger.Judge(Text, true, stamp, changed, Environment), Is.EqualTo(OmniVfxCopyState.Stale), "元が変わった");
            Assert.That(OmniVfxCopyLedger.Judge(Text, true, stamp, Text, "other"), Is.EqualTo(OmniVfxCopyState.Stale), "版が変わった");
            Assert.That(OmniVfxCopyLedger.Judge(changed, true, stamp, Text, Environment), Is.EqualTo(OmniVfxCopyState.Edited));
            Assert.That(OmniVfxCopyLedger.Judge(changed, false, none, Text, Environment), Is.EqualTo(OmniVfxCopyState.Foreign));
            Assert.That(OmniVfxCopyLedger.Judge(Text, false, none, Text, Environment), Is.EqualTo(OmniVfxCopyState.Stale),
                "印を書く前に止まった写しは、作り直せる");
        }

        [Test]
        public void 検査はパスの数と名前と対数の処理を見る()
        {
            var forward = new OmniVfxCopyInspector.PassRecord("Forward", true);
            var shadow = new OmniVfxCopyInspector.PassRecord("ShadowCaster", true);
            var plainForward = new OmniVfxCopyInspector.PassRecord("Forward", false);
            var plainShadow = new OmniVfxCopyInspector.PassRecord("ShadowCaster", false);
            var source = new[] { plainForward, plainShadow };

            Assert.That(OmniVfxCopyInspector.Compare(source, new[] { shadow, forward }), Is.Null, "順番だけの違い");
            Assert.That(OmniVfxCopyInspector.Compare(source, new[] { forward }), Is.Not.Null, "パスが減った");
            Assert.That(OmniVfxCopyInspector.Compare(source, new[] { forward, shadow, shadow }), Is.Not.Null, "パスが増えた");
            StringAssert.Contains("ShadowCaster", OmniVfxCopyInspector.Compare(source, new[] { forward, plainShadow }));
        }
    }
}
