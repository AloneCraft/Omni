using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary><see cref="OmniDistributionPackageBuilder"/> の依存検査の部品を確かめます。</summary>
    public sealed class OmniDistributionPackageBuilderTests
    {
        [Test]
        public void IsShippedOrPackageAsset()
        {
            var package = new HashSet<string> { "Assets/Omni/Core/Verification/Hub.unity" };
            {
                //配布物に含まれる資産
                Assert.That(OmniDistributionPackageBuilder.IsShippedOrPackageAsset(
                    "Assets/Omni/Core/Verification/Hub.unity", package), Is.True);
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
        public void RewriteDevelopmentPaths()
        {
            {
                //デモは取り込み先のSamplesへ、それ以外の本体はpackageへ
                Assert.That(
                    OmniDistributionPackageBuilder.RewriteDevelopmentPaths(
                        "Assets/Omni/Demos/CosmicScale/A.shader と Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"),
                    Is.EqualTo(
                        "Assets/Samples/Omni/0.1.0/Demos/CosmicScale/A.shader と " +
                        "Packages/com.omni.rendering/Runtime/Sharders/RadialInject.hlsl"));
            }
            {
                //対象が無い本文は変わらない
                Assert.That(OmniDistributionPackageBuilder.RewriteDevelopmentPaths("Packages/x/y"), Is.EqualTo("Packages/x/y"));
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
            StringAssert.Contains("\"name\": \"com.omni.rendering\"", json);
            StringAssert.Contains("\"displayName\": \"Omni\"", json);
            StringAssert.Contains("\"version\": \"0.1.0\"", json);
            StringAssert.DoesNotContain("author", json);
            StringAssert.DoesNotContain("kazuh", json);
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
