using System;
using System.IO;
using Omni.Converter;
using NUnit.Framework;
using UnityEditor;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 旧 absolute-world GPU schema を持つ生成マテリアルを、元材質から安全に再生成する
    /// 一回限りの移行コマンドの事前条件を検証します。
    /// </summary>
    [TestFixture]
    public sealed class RadialMaterialSchemaMigrationTests
    {
        [Test]
        public void CreatePreflight_ResolvesEveryExpectedCandidateWithoutWritingCameraCombinationScene()
        {
            string scenePath = Path.GetFullPath(
                RadialMaterialSchemaMigration.CameraCombinationVerificationScenePath);
            byte[] before = File.ReadAllBytes(scenePath);

            RadialMaterialSchemaMigration.Preflight preflight =
                RadialMaterialSchemaMigration.CreatePreflight();

            byte[] after = File.ReadAllBytes(scenePath);

            Assert.That(
                preflight.CandidateCount,
                Is.EqualTo(RadialMaterialSchemaMigration.ExpectedCandidateCount));
            Assert.That(
                preflight.PackageCandidateCount,
                Is.EqualTo(RadialMaterialSchemaMigration.ExpectedPackageCandidateCount));
            Assert.That(preflight.Items.Count, Is.EqualTo(preflight.CandidateCount));
            Assert.That(preflight.SceneSha256, Is.Not.Empty);
            Assert.That(preflight.Failures, Is.Empty,
                string.Join(Environment.NewLine, preflight.Failures));
            CollectionAssert.AreEqual(before, after,
                "事前検証はCameraCombinationVerification.unityを書き換えてはいけません。");

            int packageItems = 0;
            foreach (RadialMaterialSchemaMigration.Item item in preflight.Items)
            {
                Assert.That(item.Generated, Is.Not.Null);
                Assert.That(item.Source, Is.Not.Null);
                Assert.That(item.GeneratedPath, Is.Not.Empty);
                Assert.That(item.GeneratedGuid, Is.Not.Empty);
                Assert.That(AssetDatabase.AssetPathToGUID(item.GeneratedPath), Is.EqualTo(item.GeneratedGuid));
                Assert.That(OmniGuidManifest.ResolveSource(item.GeneratedPath), Is.SameAs(item.Source));
                if (item.GeneratedPath.StartsWith("Assets/Omni/Generated/Packages/",
                    StringComparison.OrdinalIgnoreCase))
                {
                    packageItems++;
                }
            }

            Assert.That(
                packageItems,
                Is.EqualTo(RadialMaterialSchemaMigration.ExpectedPackageCandidateCount));
        }
    }
}
