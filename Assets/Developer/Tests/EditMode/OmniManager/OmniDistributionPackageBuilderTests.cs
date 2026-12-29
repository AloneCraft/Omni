using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Development.ShaderManufacturing;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary><see cref="OmniDistributionPackageBuilder"/> の依存検査の部品を確かめます。</summary>
    public sealed class OmniDistributionPackageBuilderTests
    {
        [TestCase("#include \"Assets/Omni/Core/Runtime/Sharders/Radial.hlsl\"")]
        [TestCase("{\"path\":\"Assets/Omni/Core/Runtime/Sharders/Radial.hlsl\"}")]
        public void UrpCandidateShaderPathsTargetInstalledCore(string source)
        {
            byte[] output = OmniUrpProfileCandidateBuilder.RewriteShaderForDistribution(Encoding.UTF8.GetBytes(source));
            Assert.That(Encoding.UTF8.GetString(output),
                Is.EqualTo(source.Replace("Assets/Omni/Core/", "Packages/com.alonecraft.omni/")));
            Assert.That(OmniUrpProfileCandidateBuilder.RewriteShaderForDistribution(output), Is.EqualTo(output));
        }

        [Test]
        public void DistributionCandidateUsesTheComputedShaderGuidAndCurrentImporterSettings()
        {
            const string path = "Shaders/ScreenSpaceShadows.shader.meta";
            const string computed = "4b6662ad33ab72f4d96cbd9a60a72c73";
            const string imported = "34d89b9b7dd5b4e46b7ce034e828ac76";
            string source = "fileFormatVersion: 2\r\nguid: " + imported + "\r\nShaderImporter:\r\n  userData: current\r\n";
            var generated = new Dictionary<string, byte[]> { [path] = Encoding.UTF8.GetBytes(source) };
            OmniUrpProfileCandidateBuilder.UseComputedShaderGuids(generated,
                asset => asset == "Shaders/ScreenSpaceShadows.shader" ? computed : null);
            Assert.That(Encoding.UTF8.GetString(generated[path]), Is.EqualTo(source.Replace(imported, computed)));
        }

        [Test]
        public void DistributionCandidateRejectsChangingAReferencedGeneratedGuid()
        {
            const string path = "Shaders/ScreenSpaceShadows.shader.meta";
            const string computed = "4b6662ad33ab72f4d96cbd9a60a72c73";
            const string imported = "34d89b9b7dd5b4e46b7ce034e828ac76";
            var generated = new Dictionary<string, byte[]>
            {
                [path] = Encoding.UTF8.GetBytes("guid: " + imported + "\n"),
                ["Shaders/Consumer.shadergraph"] = Encoding.UTF8.GetBytes("{\"guid\":\"" + imported + "\"}")
            };
            Assert.That(() => OmniUrpProfileCandidateBuilder.UseComputedShaderGuids(generated, _ => computed),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains("references the Shader GUID"));
        }

        [Test]
        public void IsShippedOrPackageAsset()
        {
            var package = new HashSet<string> { "Assets/Developer/Verification/Core/Hub.unity" };
            {
                //配布物に含まれる資産
                Assert.That(OmniDistributionPackageBuilder.IsShippedOrPackageAsset(
                    "Assets/Developer/Verification/Core/Hub.unity", package), Is.True);
            }
            {
                //packageの資産と、Assets外の組込み資源
                Assert.That(OmniDistributionPackageBuilder.IsShippedOrPackageAsset(
                    "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Decal.mat", package), Is.True);
                Assert.That(OmniDistributionPackageBuilder.IsShippedOrPackageAsset(
                    "Resources/unity_builtin_extra", package), Is.True);
            }
            {
                //配布物に無いAssets内の資産（開発用のURP資産、取り込んだサンプル）
                Assert.That(OmniDistributionPackageBuilder.IsShippedOrPackageAsset(
                    "Assets/Settings/PC/PC_High.asset", package), Is.False);
                Assert.That(OmniDistributionPackageBuilder.IsShippedOrPackageAsset(
                    "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/Decals/PaintSplat/PaintSplat_Mat.mat",
                    package), Is.False);
            }
        }

        [Test]
        public void ReadAssemblyReferences()
        {
            {
                //名前とGUIDの参照をそのまま返す
                CollectionAssert.AreEqual(
                    new[] { "Radial.Runtime", "GUID:0123456789abcdef0123456789abcdef" },
                    OmniDistributionPackageBuilder.ReadAssemblyReferences(
                        "{\"name\":\"A\",\"references\":[\"Radial.Runtime\",\"GUID:0123456789abcdef0123456789abcdef\"]}")
                        .ToArray());
            }
            {
                //referencesが無ければ空
                CollectionAssert.IsEmpty(
                    OmniDistributionPackageBuilder.ReadAssemblyReferences("{\"name\":\"A\"}"));
            }
        }

        [Test]
        public void ReadUnityPackageGuids()
        {
            const string guid = "0123456789abcdef0123456789abcdef";
            byte[] archive = CreateTarGz(
                guid + "/pathname", "Assets/Example.mat",
                guid + "/asset", "material",
                "./" + guid.ToUpperInvariant() + "/asset.meta", "meta");
            HashSet<string> guids;
            using (var stream = new MemoryStream(archive))
            {
                guids = OmniDistributionPackageBuilder.ReadUnityPackageGuids(stream);
            }
            CollectionAssert.AreEquivalent(new[] { guid }, guids);
        }

        [Test]
        public void UnpublishedDemos_AreExcludedFromBothDistributionRoutes()
        {
            Assert.That(OmniDistributionPackageBuilder.IsDistributedDemoPath("Assets/Omni/Demos/Earth2"), Is.False);
            Assert.That(OmniDistributionPackageBuilder.IsDistributedDemoPath("Assets/Omni/Demos/Earth2/Earth2.unity"), Is.False);
            Assert.That(OmniDistributionPackageBuilder.IsDistributedDemoPath("Assets/Omni/Demos/Earth2Other/A.mat"), Is.True);
            Assert.That(OmniDistributionPackageBuilder.IsDistributedDemoPath("Assets/Omni/Demos/Moon/Moon.unity"), Is.True);
            Assert.That(
                OmniDistributionPackageBuilder.IsDistributedDemoPath("Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity"), Is.True);

            // .NET の道具で作る配布物（zip・unitypackage・Samples）も、同じデモを外す。
            string settings = File.ReadAllText(OmniDistributionPackageBuilder.SigningSettingsPath);
            string[][] configured = Regex.Matches(settings, "\"excludeFolders\"\\s*:\\s*\\[([^\\]]*)\\]")
                .Cast<Match>()
                .Select(list => Regex.Matches(list.Groups[1].Value, "\"([^\"]+)\"")
                    .Cast<Match>().Select(item => item.Groups[1].Value).ToArray())
                .ToArray();
            Assert.That(configured, Has.Length.EqualTo(2));
            foreach (string[] folders in configured)
            {
                Assert.That(folders, Is.EquivalentTo(OmniDistributionPackageBuilder.UnpublishedDemoRoots));
            }
        }

        [Test]
        public void RewriteDevelopmentPaths()
        {
            {
                //デモは取り込み先のSamplesへ、それ以外の本体はpackageへ
                Assert.That(
                    OmniDistributionPackageBuilder.RewriteDevelopmentPaths(
                        "Assets/Omni/Demos/CosmicScale/A.shader と Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"),
                    Is.EqualTo(
                        "Assets/Samples/Omni/0.1.0/Demos/CosmicScale/A.shader と " +
                        "Packages/com.alonecraft.omni/Runtime/Sharders/RadialInject.hlsl"));
            }
            {
                //対象が無い本文は変わらない
                Assert.That(OmniDistributionPackageBuilder.RewriteDevelopmentPaths("Packages/x/y"), Is.EqualTo("Packages/x/y"));
                Assert.That(
                    OmniDistributionPackageBuilder.RewriteDevelopmentPaths(
                        "Assets/Omni/Experimental/Core/Nature/Shaders/ProceduralTree.shader"),
                    Is.EqualTo(
                        "Assets/Samples/Omni/0.1.0/Experimental/Core/Nature/Shaders/ProceduralTree.shader"));
            }
        }

        [Test]
        public void TarWriter_RoundTripsGuidsAndSplitsLongNames()
        {
            const string guid = "0123456789abcdef0123456789abcdef";
            byte[] archive;
            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, CompressionMode.Compress, true))
                {
                    var tar = new OmniDistributionPackageBuilder.TarWriter(gzip);
                    tar.AddFile(guid + "/pathname", Encoding.UTF8.GetBytes("Assets/Example.mat"));
                    tar.AddFile(guid + "/asset", new byte[700]);
                    tar.Finish();
                }
                archive = output.ToArray();
            }
            using (var stream = new MemoryStream(archive))
            {
                CollectionAssert.AreEquivalent(
                    new[] { guid }, OmniDistributionPackageBuilder.ReadUnityPackageGuids(stream));
            }

            string longName = "package/" + new string('a', 60) + "/" + new string('b', 60) + "/file.txt";
            OmniDistributionPackageBuilder.TarWriter.SplitName(longName, out string prefix, out string shortName);
            Assert.That(prefix + "/" + shortName, Is.EqualTo(longName));
            Assert.That(shortName.Length, Is.LessThanOrEqualTo(100));
            Assert.Throws<InvalidOperationException>(() =>
                OmniDistributionPackageBuilder.TarWriter.SplitName(new string('x', 300), out _, out _));
        }

        [Test]
        public void PackageJson_NamesThePackageWithoutPersonalNames()
        {
            string json = OmniDistributionPackageBuilder.BuildPackageJson();
            StringAssert.Contains("\"name\": \"com.alonecraft.omni\"", json);
            StringAssert.Contains("\"displayName\": \"Omni\"", json);
            StringAssert.Contains("\"version\": \"0.1.0\"", json);
            StringAssert.Contains("\"unity\": \"6000.7\"", json);
            StringAssert.Contains("\"unityRelease\": \"1f1\"", json);
            StringAssert.Contains("\"com.unity.nuget.newtonsoft-json\": \"3.2.2\"", json);
            StringAssert.DoesNotContain("com.unity.cinemachine", json);
            StringAssert.DoesNotContain("com.unity.timeline", json);
            StringAssert.DoesNotContain("com.unity.entities", json);
            StringAssert.Contains("\"author\": {\"name\": \"" + OmniDistributionPackageBuilder.PublisherName + "\"}", json);
            StringAssert.Contains("\"publisherName\": \"" + OmniDistributionPackageBuilder.PublisherName + "\"",
                System.IO.File.ReadAllText("Packaging/packages.json"));
            StringAssert.DoesNotContain("kazuh", json);
        }

        [Test]
        public void AssetStorePackage_AdvertisesQuickStartWithoutExperimentalDependency()
        {
            string json = OmniDistributionPackageBuilder.BuildPackageJson();
            StringAssert.Contains("\"displayName\": \"Quick Start\"", json);
            StringAssert.Contains("\"path\": \"Samples~/QuickStart\"", json);
            StringAssert.DoesNotContain("com.alonecraft.omni.experimental", json);
        }

        [Test]
        public void AssetStoreDemo_ResolvesExperimentalThroughTheInstalledPackage()
        {
            string rewritten = OmniDistributionPackageBuilder.RewriteDevelopmentPaths(
                "Assets/Omni/Experimental/Core/VirtualGeometry/Runtime/Example.compute",
                externalExperimental: true);
            Assert.That(rewritten, Is.EqualTo(
                "Packages/com.alonecraft.omni.experimental/VirtualGeometry/Runtime/Example.compute"));
        }

        /// <summary>同じ値を 2 か所に書いているので、食い違いを見つけます。依存の版は、開発に使う manifest と同じにします。</summary>
        [Test]
        public void PackageJson_MatchesTheDistributionDefinition()
        {
            string json = OmniDistributionPackageBuilder.BuildPackageJson();
            var package = UnityEngine.JsonUtility.FromJson<PackageFile>(json);
            var definition = UnityEngine.JsonUtility.FromJson<DistributionFile>(
                File.ReadAllText(OmniDistributionPackageBuilder.SigningSettingsPath));
            Assert.That(package.unity + "." + package.unityRelease, Is.EqualTo(definition.minimumUnity));
            Assert.That(package.name, Is.EqualTo(definition.core.name));
            Assert.That(package.displayName, Is.EqualTo(definition.core.displayName));
            Assert.That(package.description, Is.EqualTo(definition.core.description));
            Assert.That(package.keywords, Is.EqualTo(definition.core.keywords));
            Assert.That(package.license, Is.EqualTo(definition.license));
            Assert.That(package.author.name, Is.EqualTo(definition.publisherName));

            string dependencyText = Regex.Match(json, "\"dependencies\"\\s*:\\s*\\{([^}]*)\\}").Groups[1].Value;
            Match[] dependencies = Regex.Matches(dependencyText, "\"([^\"]+)\"\\s*:\\s*\"([^\"]+)\"").Cast<Match>().ToArray();
            Assert.That(dependencies.Select(x => x.Groups[1].Value), Is.EqualTo(definition.core.dependencies));
            string installed = File.ReadAllText("Packages/packages-lock.json");
            foreach (Match dependency in dependencies)
            {
                string name = dependency.Groups[1].Value;
                Match version = Regex.Match(installed, "\"" + Regex.Escape(name) + "\"\\s*:\\s*\\{\\s*\"version\"\\s*:\\s*\"([^\"]+)\"");
                Assert.That(dependency.Groups[2].Value, Is.EqualTo(version.Groups[1].Value), name);
            }
        }

        [Serializable] private sealed class PackageFile
        {
            public string name, displayName, unity, unityRelease, license, description;
            public string[] keywords;
            public PackageAuthor author;
        }
        [Serializable] private sealed class PackageAuthor { public string name; }
        [Serializable] private sealed class DistributionFile
        {
            public string minimumUnity, license, publisherName;
            public DistributionCore core;
        }
        [Serializable] private sealed class DistributionCore
        {
            public string name, displayName, description;
            public string[] keywords, dependencies;
        }

        [Test]
        public void ParseSigningOrganizationId_ReadsTheKeyAndRejectsMissingOrInvalid()
        {
            //packages.json のほかのキーがあっても、署名の組織IDだけを読む（前後の空白は除く）
            Assert.That(
                OmniDistributionPackageBuilder.ParseSigningOrganizationId(
                    "{\"_comment\":\"x\",\"signingOrganizationId\":\" 15669740438588 \",\"core\":{\"name\":\"a\"}}"),
                Is.EqualTo("15669740438588"));

            //未設定・空・使えない文字は、置き場所（ファイルとキー）を示して失敗する
            foreach (string json in new[] { null, "", "{}", "{\"signingOrganizationId\":\"\"}", "{\"signingOrganizationId\":\"a b\"}" })
            {
                var exception = Assert.Throws<InvalidOperationException>(
                    () => OmniDistributionPackageBuilder.ParseSigningOrganizationId(json));
                StringAssert.Contains("signingOrganizationId", exception.Message);
                StringAssert.Contains("Packaging/packages.json", exception.Message);
            }
        }

        [Test]
        public void PackagesJson_SetsTheSigningOrganization()
        {
            Assert.That(OmniDistributionPackageBuilder.ReadSigningOrganizationId(), Is.Not.Empty);
        }

        [Test]
        public void ReadTgzFiles_ReadsUstarNamesIncludingPrefixAndHiddenFolders()
        {
            string longName = "package/" + new string('a', 60) + "/" + new string('b', 60) + "/file.txt";
            byte[] archive;
            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, CompressionMode.Compress, true))
                {
                    var tar = new OmniDistributionPackageBuilder.TarWriter(gzip);
                    tar.AddFile("package/a.txt", Encoding.UTF8.GetBytes("A"));
                    tar.AddFile(longName, new byte[700]);
                    tar.AddFile("package/Samples~/x.txt", Encoding.UTF8.GetBytes("X"));
                    tar.Finish();
                }
                archive = output.ToArray();
            }

            var sizes = new Dictionary<string, int>();
            using (var stream = new MemoryStream(archive))
            {
                OmniDistributionPackageBuilder.ReadTgzFiles(stream, (name, content) => sizes[name] = content.Length);
            }
            Assert.That(sizes.Count, Is.EqualTo(3));
            Assert.That(sizes["package/a.txt"], Is.EqualTo(1));
            Assert.That(sizes[longName], Is.EqualTo(700));
            Assert.That(sizes["package/Samples~/x.txt"], Is.EqualTo(1));
        }

        [Test]
        public void ReadTgzFiles_UsesThePathOfAPaxHeaderAndIgnoresDirectories()
        {
            string paxPath = "package/" + new string('p', 150) + "/pax.txt";
            string record = "path=" + paxPath + "\n";
            int length = record.Length + 2;
            while (length.ToString().Length + 1 + record.Length != length)
            {
                length++;
            }
            string pax = length + " " + record;

            byte[] archive;
            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, CompressionMode.Compress, true))
                {
                    WriteTarEntry(gzip, "package/", '5', new byte[0]);
                    WriteTarEntry(gzip, "PaxHeader/pax", 'x', Encoding.UTF8.GetBytes(pax));
                    WriteTarEntry(gzip, "short", '0', Encoding.ASCII.GetBytes("data"));
                    gzip.Write(new byte[1024], 0, 1024);
                }
                archive = output.ToArray();
            }

            var read = new Dictionary<string, string>();
            using (var stream = new MemoryStream(archive))
            {
                OmniDistributionPackageBuilder.ReadTgzFiles(
                    stream, (name, content) => read[name] = Encoding.ASCII.GetString(content));
            }
            Assert.That(read.Count, Is.EqualTo(1));
            Assert.That(read[paxPath], Is.EqualTo("data"));
        }

        [Test]
        public void CompareSignedEntries_AcceptsOnlyTheSameFilesPlusOneAttestation()
        {
            var unsigned = new Dictionary<string, string>
            {
                { "package/a.txt", "h1" },
                { "package/Samples~/b.txt", "h2" },
            };

            //同じファイル・同じ内容に、署名のファイルがちょうど1つ増えただけなら問題なし（置き場所は package 内でも tar の直下でもよい）
            foreach (string attestation in new[] { "package/.attestation.p7m", ".attestation.p7m" })
            {
                var signed = new Dictionary<string, string>(unsigned) { { attestation, "zz" } };
                Assert.That(OmniDistributionPackageBuilder.CompareSignedEntries(unsigned, signed), Is.Empty, attestation);
            }

            {
                //署名のファイルが無い・複数
                Assert.That(
                    OmniDistributionPackageBuilder.CompareSignedEntries(unsigned, unsigned),
                    Has.Some.Matches<string>(message => message.Contains(".attestation.p7m")));
                var twice = new Dictionary<string, string>(unsigned)
                {
                    { "package/.attestation.p7m", "z1" },
                    { ".attestation.p7m", "z2" },
                };
                Assert.That(
                    OmniDistributionPackageBuilder.CompareSignedEntries(unsigned, twice),
                    Has.Some.Matches<string>(message => message.Contains("2 個")));
            }

            {
                //署名で Samples~ が落ちた・内容が変わった・知らないファイルが増えた
                var broken = new Dictionary<string, string>
                {
                    { "package/a.txt", "changed" },
                    { "package/extra.txt", "x" },
                    { "package/.attestation.p7m", "zz" },
                };
                List<string> problems = OmniDistributionPackageBuilder.CompareSignedEntries(unsigned, broken);
                Assert.That(problems, Has.Some.EqualTo("署名後に無くなったファイル: Samples~/b.txt"));
                Assert.That(problems, Has.Some.EqualTo("署名後に内容が変わったファイル: a.txt"));
                Assert.That(problems, Has.Some.EqualTo("署名後に増えたファイル: extra.txt"));
                Assert.That(problems.Count, Is.EqualTo(3));
            }
        }

        [Test]
        public void IsAcceptablePackageJsonChange_AllowsFormattingAndAdditionsButNotChangesOrRemovals()
        {
            const string before = "{\n  \"name\": \"com.alonecraft.omni\",\n  \"version\": \"0.1.0\"\n}\n";

            //同じ・整形(空白、改行、字下げ)だけの違いは許す
            Assert.That(OmniDistributionPackageBuilder.IsAcceptablePackageJsonChange(before, before, out _), Is.True);
            Assert.That(
                OmniDistributionPackageBuilder.IsAcceptablePackageJsonChange(
                    before, "{\"name\":\"com.alonecraft.omni\",\"version\":\"0.1.0\"}", out string formatting),
                Is.True);
            StringAssert.Contains("空白", formatting);

            //文字列の中の空白は整形ではない(値の変更として扱う)
            Assert.That(
                OmniDistributionPackageBuilder.IsAcceptablePackageJsonChange(
                    "{\"displayName\":\"Omni X\"}", "{\"displayName\":\"OmniX\"}", out _),
                Is.False);

            //項目が増えただけ(前の行のカンマが増える)は許し、増えた行を説明に出す
            const string added = "{\n  \"name\": \"com.alonecraft.omni\",\n  \"version\": \"0.1.0\",\n  \"extra\": \"x\"\n}\n";
            Assert.That(OmniDistributionPackageBuilder.IsAcceptablePackageJsonChange(before, added, out string addedDetail), Is.True);
            StringAssert.Contains("\"extra\":\"x\"", addedDetail);

            //実測した Client.Pack の出力: 配列が複数行に整形し直され、末尾に repository(git の情報)が足される
            const string packBefore = "{\n  \"name\": \"com.alonecraft.omni\",\n  \"keywords\": [\"rendering\", \"URP\"],\n  \"samples\": [\n    { \"displayName\": \"Quick Start\", \"path\": \"Samples~/QuickStart\" }\n  ]\n}\n";
            const string packAfter = "{\n  \"name\": \"com.alonecraft.omni\",\n  \"keywords\": [\n    \"rendering\",\n    \"URP\"\n  ],\n  \"samples\": [\n    {\n      \"displayName\": \"Quick Start\",\n      \"path\": \"Samples~/QuickStart\"\n    }\n  ],\n  \"repository\": {\n    \"url\": \"https://github.com/AloneCraft/Omni.git\",\n    \"type\": \"git\",\n    \"revision\": \"3c688c4e71f888be84145e3bdfe275d470a6554b\"\n  }\n}";
            Assert.That(
                OmniDistributionPackageBuilder.IsAcceptablePackageJsonChange(packBefore, packAfter, out string packDetail),
                Is.True);
            StringAssert.Contains("\"repository\"", packDetail);

            //途中への挿入(末尾ではない)や、末尾の追加と値の変更の同時は許さない
            Assert.That(
                OmniDistributionPackageBuilder.IsAcceptablePackageJsonChange(
                    "{\"a\":1,\"b\":2}", "{\"a\":1,\"x\":0,\"b\":2}", out _),
                Is.False);
            Assert.That(
                OmniDistributionPackageBuilder.IsAcceptablePackageJsonChange(
                    "{\"a\":1}", "{\"a\":2,\"b\":3}", out _),
                Is.False);

            //値が変わった・項目が無くなった場合は許さない
            Assert.That(
                OmniDistributionPackageBuilder.IsAcceptablePackageJsonChange(
                    before, before.Replace("0.1.0", "0.2.0"), out string changedDetail),
                Is.False);
            StringAssert.Contains("\"version\":\"0.1.0\"", changedDetail);
            Assert.That(
                OmniDistributionPackageBuilder.IsAcceptablePackageJsonChange(
                    before, "{\n  \"name\": \"com.alonecraft.omni\"\n}\n", out _),
                Is.False);
        }

        [Test]
        public void CompareSignedEntries_AcceptsAContentChangeOnlyWhenThePredicateAllows()
        {
            var unsigned = new Dictionary<string, string> { { "package/package.json", "h1" }, { "package/a.txt", "h2" } };
            var signed = new Dictionary<string, string>
            {
                { "package/package.json", "changed" },
                { "package/a.txt", "h2" },
                { "package/.attestation.p7m", "zz" },
            };

            //判定が無ければ、package.json の変更は問題
            Assert.That(
                OmniDistributionPackageBuilder.CompareSignedEntries(unsigned, signed),
                Has.Some.EqualTo("署名後に内容が変わったファイル: package.json"));

            //判定が許せば問題なし。ただし、許すのは判定が許した名前だけ(a.txt が変われば問題)
            Assert.That(
                OmniDistributionPackageBuilder.CompareSignedEntries(unsigned, signed, name => name == "package.json"),
                Is.Empty);
            signed["package/a.txt"] = "other";
            Assert.That(
                OmniDistributionPackageBuilder.CompareSignedEntries(unsigned, signed, name => name == "package.json"),
                Has.Some.EqualTo("署名後に内容が変わったファイル: a.txt"));
        }

        /// <summary>種別（'0' ファイル、'x' pax、'5' フォルダ）を指定して、ustar の1エントリを書きます。</summary>
        private static void WriteTarEntry(Stream stream, string name, char type, byte[] content)
        {
            var header = new byte[512];
            Encoding.ASCII.GetBytes(name).CopyTo(header, 0);
            Encoding.ASCII.GetBytes(Convert.ToString(content.Length, 8).PadLeft(11, '0')).CopyTo(header, 124);
            header[156] = (byte)type;
            stream.Write(header, 0, header.Length);
            var block = new byte[(content.Length + 511) / 512 * 512];
            content.CopyTo(block, 0);
            stream.Write(block, 0, block.Length);
        }

        /// <summary>名前と内容の組からustar形式のtar.gzを作ります（検査に必要な項目だけ）。</summary>
        private static byte[] CreateTarGz(params string[] entries)
        {
            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, CompressionMode.Compress, true))
                {
                    for (int index = 0; index < entries.Length; index += 2)
                    {
                        byte[] content = Encoding.ASCII.GetBytes(entries[index + 1]);
                        var header = new byte[512];
                        Encoding.ASCII.GetBytes(entries[index]).CopyTo(header, 0);
                        Encoding.ASCII.GetBytes(Convert.ToString(content.Length, 8).PadLeft(11, '0'))
                            .CopyTo(header, 124);
                        header[156] = (byte)'0';
                        gzip.Write(header, 0, header.Length);
                        var block = new byte[(content.Length + 511) / 512 * 512];
                        content.CopyTo(block, 0);
                        gzip.Write(block, 0, block.Length);
                    }
                    gzip.Write(new byte[1024], 0, 1024);
                }
                return output.ToArray();
            }
        }
    }
}
