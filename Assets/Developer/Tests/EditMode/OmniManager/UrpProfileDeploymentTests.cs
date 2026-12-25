using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Omni.VersionedConversion;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>同梱の写しを Project へ入れる処理を、空のフォルダーで確かめます（資産は作りません）。</summary>
    public sealed class UrpProfileDeploymentTests
    {
        private const string Profile = "6000.7.1f1-URP17.7.0";
        private const string Lit = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
        private const string Hlsl = "Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl";
        private const string Meta = "fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\n";
        private const string HlslMeta = "fileFormatVersion: 2\nguid: fedcba9876543210fedcba9876543210\n";

        private string root;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetFullPath("Temp"), "UrpProfileDeploymentTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(root, true);

        [Test]
        public void その場で変換した写しを同梱の写しに入れ替え元へも戻せる()
        {
            Write("Assets/Radial/" + Lit, "old shader");
            Write("Assets/Radial/" + Lit + ".meta", Meta + "ShaderImporter:\n  userData: \n");
            Write("Assets/Radial/" + Hlsl, "old hlsl");
            Write("Assets/Radial/" + Hlsl + ".meta", HlslMeta);
            var deployment = new UrpProfileDeployment(root);

            var journal = Prepare(deployment, Bundled());
            deployment.WriteFiles(journal, forward: true);
            deployment.VerifyFiles(journal, forward: true);

            Assert.That(Read("Assets/Radial/" + Lit), Is.EqualTo("new shader"));
            Assert.That(Read("Assets/Radial/" + Hlsl), Is.EqualTo("new hlsl"));

            deployment.WriteFiles(deployment.LoadJournal(journal.id), forward: false);
            Assert.That(Read("Assets/Radial/" + Lit), Is.EqualTo("old shader"));
            Assert.That(Read("Assets/Radial/" + Hlsl), Is.EqualTo("old hlsl"));
        }

        [Test]
        public void 番号が変わるシェーダーだけを知らせる()
        {
            Write("Assets/Radial/" + Lit, "old shader");
            Write("Assets/Radial/" + Lit + ".meta", HlslMeta.Replace("fedc", "0000"));
            Write("Assets/Radial/" + Hlsl, "old hlsl");
            Write("Assets/Radial/" + Hlsl + ".meta", Meta.Replace("0123", "1111"));
            var deployment = new UrpProfileDeployment(root);

            Assert.That(deployment.ShadersWithChangedGuid(Prepare(deployment, Bundled())), Is.EqualTo(new[] { "Assets/Radial/" + Lit }));

            Write("Assets/Radial/" + Lit + ".meta", Meta + "ShaderImporter:\n  userData: \n");
            Assert.That(deployment.ShadersWithChangedGuid(Prepare(deployment, Bundled())), Is.Empty);
        }

        [Test]
        public void 変換器の置き場所にある知らないファイルは上書きしない()
        {
            const string converter = UrpProfileDeployment.ConverterRoot + "Entry.cs";
            Write(converter, "unknown");
            var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["Entry.cs"] = Bytes("class Entry {}"), ["Entry.cs.meta"] = Bytes(Meta),
                [UrpProfileDeployment.ConverterAssembly + ".asmdef"] =
                    Bytes("{\"name\":\"Omni.ActiveShaderConverter\",\"includePlatforms\":[\"Editor\"],\"autoReferenced\":false}"),
                [UrpProfileDeployment.ConverterAssembly + ".asmdef.meta"] = Bytes(HlslMeta),
            };

            Assert.That(() => new UrpProfileDeployment(root).Prepare(new UrpProfileDeployment.State(), Profile,
                    new ResolvedUrpProfileFiles(files, "converter"), Bundled(), (path, before, after) => { },
                    new List<UrpProfileDeployment.ShaderIdentity>()),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains(converter));
            Assert.That(Read(converter), Is.EqualTo("unknown"));
        }

        [Test]
        public void ShaderGraphのファイルの中の材質は使用中と数えない()
        {
            const string graph = "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree9_URP.shadergraph";
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath(graph);
            Assert.That(UrpProfileActivation.ShaderFileUsedBy(assets.OfType<Material>().Single()), Is.Null);

            var user = new Material(assets.OfType<Shader>().Single());
            try { Assert.That(UrpProfileActivation.ShaderFileUsedBy(user), Is.EqualTo(graph)); }
            finally { Object.DestroyImmediate(user); }
        }

        private static UrpProfileDeployment.Journal Prepare(UrpProfileDeployment deployment, ResolvedUrpProfileFiles shaders) =>
            deployment.Prepare(new UrpProfileDeployment.State(), Profile, null, shaders, (path, before, after) => { },
                new List<UrpProfileDeployment.ShaderIdentity>());

        private static ResolvedUrpProfileFiles Bundled() => new ResolvedUrpProfileFiles(
            new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
            {
                [Lit] = Bytes("new shader"), [Lit + ".meta"] = Bytes(Meta),
                [Hlsl] = Bytes("new hlsl"), [Hlsl + ".meta"] = Bytes(HlslMeta),
            }, "shaders");

        private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
        private string Read(string path) => File.ReadAllText(Path.Combine(root, path));

        private void Write(string path, string text)
        {
            string file = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, text);
        }
    }
}
